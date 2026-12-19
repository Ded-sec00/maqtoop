namespace Maqtoop.Desktop.Core;

public sealed record SessionStamp(Session Session, long Generation);

/// <summary>In-memory identity lease. Each lifecycle transition invalidates all older work.</summary>
public sealed class SessionGuard : IDisposable
{
    private readonly SynchronizationContext context = SynchronizationContext.Current
        ?? throw new InvalidOperationException("Create the session guard on the UI synchronization context.");
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private readonly Timer timer;
    private readonly Timer expiryTimer;
    private bool disposed;
    private long operation;
    private int consecutiveHeartbeatFailures;
    public SessionGuard(ICatalogApi api, string requiredRole, TimeSpan? heartbeat = null)
    {
        if (requiredRole is not ("admin" or "merchant")) throw new ArgumentException("Unsupported desktop role.");
        Api = api; RequiredRole = requiredRole;
        var period = heartbeat ?? TimeSpan.FromSeconds(30);
        timer = new Timer(_ => Dispatch(Tick), null, period, period);
        expiryTimer = new Timer(_ => Dispatch(() =>
        {
            if (Current is not { } session) return;
            var remaining = session.ExpiresAt - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) Clear("انتهت الجلسة. سجل الدخول مجددًا.");
            else expiryTimer!.Change(remaining, Timeout.InfiniteTimeSpan);
        }), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }
    public ICatalogApi Api { get; }
    public string RequiredRole { get; }
    public Session? Current { get; private set; }
    public long Generation { get; private set; }
    public bool IsSuspended { get; private set; }
    public bool IsBusy { get; private set; }
    public bool IsActive => !disposed && Current is not null && !IsSuspended && Current.ExpiresAt > DateTimeOffset.UtcNow;
    public string? Error { get; private set; }
    public event EventHandler? Changed;
    private void Dispatch(Action action)
    {
        if (Environment.CurrentManagedThreadId != ownerThread) context.Post(_ => { if (!disposed) action(); }, null);
        else if (!disposed) action();
    }
    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Session state must be accessed on its UI thread.");
    }
    private void Notify() => Dispatch(() => Changed?.Invoke(this, EventArgs.Empty));
    private void Clear(string? error = null)
    { operation++; Generation++; Current = null; expiryTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); IsBusy = false; IsSuspended = false; consecutiveHeartbeatFailures = 0; Error = error; Notify(); }
    private async void Tick() => await HeartbeatOnceAsync();
    internal async Task HeartbeatOnceAsync()
    {
        if (Current is null || disposed) return;
        if (Current.ExpiresAt <= DateTimeOffset.UtcNow) { Clear("انتهت الجلسة. سجل الدخول مجددًا."); return; }
        if (IsBusy || IsSuspended) return;
        var stamp = new SessionStamp(Current, Generation); var ticket = operation;
        try
        {
            var identity = await Api.MeAsync(stamp.Session.Token);
            if (!Owns(stamp) || ticket != operation) return;
            if (!IdentityMatches(stamp.Session, identity) || stamp.Session.ExpiresAt <= DateTimeOffset.UtcNow)
            { Clear("انتهت صلاحية الوصول. سجل الدخول مجددًا."); return; }
            consecutiveHeartbeatFailures = 0;
        }
        catch (Exception ex)
        {
            if (!Owns(stamp) || ticket != operation) return;
            if (HandleDenied(ex, stamp)) return;
            consecutiveHeartbeatFailures++;
            if (consecutiveHeartbeatFailures >= 3)
            { IsSuspended = true; Generation++; Error = SafeError(ex); Notify(); }
        }
    }
    public SessionStamp? Capture()
    {
        VerifyAccess();
        if (Current?.ExpiresAt <= DateTimeOffset.UtcNow) Clear("انتهت الجلسة. سجل الدخول مجددًا.");
        return IsActive ? new(Current!, Generation) : null;
    }
    public bool IsCurrent(SessionStamp stamp) => IsActive && ReferenceEquals(Current, stamp.Session) && Generation == stamp.Generation;
    private bool Owns(SessionStamp stamp) => !disposed && ReferenceEquals(Current, stamp.Session) && Generation == stamp.Generation;
    public bool HandleDenied(Exception failure, SessionStamp stamp)
    {
        VerifyAccess();
        if (failure is not ApiException { Status: 401 or 403 } || !Owns(stamp)) return false;
        Clear(failure.Message); return true;
    }
    private bool IdentityMatches(Session session, Identity identity) => identity.AccountId == session.AccountId && identity.LoginName == session.LoginName && identity.Role == RequiredRole && session.Role == RequiredRole;
    public async Task<bool> LoginAsync(string name, string password)
    {
        VerifyAccess();
        Clear(); var ticket = ++operation; var generation = Generation;
        IsBusy = true; Notify(); Session? candidate = null;
        try
        {
            candidate = await Api.LoginAsync(name, password);
            var identity = await Api.MeAsync(candidate.Token);
            if (disposed || operation != ticket || Generation != generation || IsSuspended) { await Discard(candidate); return false; }
            if (!IdentityMatches(candidate, identity) || candidate.ExpiresAt <= DateTimeOffset.UtcNow)
            { await Discard(candidate); if (operation == ticket) Clear("هذا الحساب غير مخول لهذا التطبيق."); return false; }
            Current = candidate; Error = null; IsBusy = false; Generation++;
            expiryTimer.Change(candidate.ExpiresAt - DateTimeOffset.UtcNow > TimeSpan.Zero ? candidate.ExpiresAt - DateTimeOffset.UtcNow : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            Notify(); return true;
        }
        catch (Exception ex)
        {
            if (candidate is not null) await Discard(candidate);
            if (!disposed && operation == ticket && Generation == generation) Clear(SafeError(ex));
            return false;
        }
    }
    private async Task Discard(Session candidate) { try { await Api.LogoutAsync(candidate.Token); } catch (Exception) { /* Local invalidation does not depend on network availability. */ } }
    public async Task LogoutAsync()
    {
        VerifyAccess();
        var previous = Current; Clear();
        if (previous is not null) await Discard(previous);
    }
    public void Suspend()
    {
        VerifyAccess();
        if (disposed) return;
        operation++; Generation++; IsSuspended = true; IsBusy = false; Notify();
    }
    public Task<bool> ResumeAsync() => Validate(resume: true);
    public Task<bool> RevalidateAsync() => Validate(resume: false);
    private async Task<bool> Validate(bool resume)
    {
        VerifyAccess();
        if (disposed || Current is null || (!resume && IsSuspended)) return false;
        if (Current.ExpiresAt <= DateTimeOffset.UtcNow) { Clear("انتهت الجلسة. سجل الدخول مجددًا."); return false; }
        var stamp = new SessionStamp(Current, Generation); var ticket = ++operation;
        IsBusy = true; Notify();
        try
        {
            var identity = await Api.MeAsync(stamp.Session.Token);
            if (!Owns(stamp) || ticket != operation) return false;
            if (!IdentityMatches(stamp.Session, identity) || stamp.Session.ExpiresAt <= DateTimeOffset.UtcNow)
            { Clear("انتهت صلاحية الوصول. سجل الدخول مجددًا."); return false; }
            IsBusy = false; IsSuspended = false; consecutiveHeartbeatFailures = 0; Error = null; Notify(); return true;
        }
        catch (Exception ex)
        {
            if (Owns(stamp) && ticket == operation)
            {
                if (!HandleDenied(ex, stamp)) { IsBusy = false; IsSuspended = true; Generation++; Error = SafeError(ex); Notify(); }
            }
            return false;
        }
    }
    private static string SafeError(Exception ex) => ex is ApiException error ? error.Message : "تعذر التحقق من الجلسة. حاول مجددًا.";
    public void Dispose()
    {
        VerifyAccess();
        if (disposed) return;
        Clear(); disposed = true; timer.Dispose(); expiryTimer.Dispose(); Api.Dispose();
    }
}
