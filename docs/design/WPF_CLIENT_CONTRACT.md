# WPF desktop implementation seams

**امتداد العقد.** تستخدم واجهتا التاجر والإدارة [عقد مراجعة خيارات الضمان](WARRANTY_INTERNAL_API.md).


1 December 2026. Internal implementation contract for parallel migration; API/SQL contracts do not change.

## Projects
- apps/desktop/Maqtoop.Desktop.Core — net10.0, BCL only; namespace Maqtoop.Desktop.Core.
- apps/desktop/Maqtoop.Desktop.UI — net10.0-windows UseWPF=true, namespace Maqtoop.Desktop.UI; common styles and helpers.
- apps/desktop/Maqtoop.Admin — WPF WinExe; namespace Maqtoop.Admin.
- apps/desktop/Maqtoop.Merchant — WPF WinExe; namespace Maqtoop.Merchant.
- apps/desktop/Maqtoop.Desktop.Tests — Windows STA executable acceptance runner; real HTTP/PostgreSQL plus meaningful state checks, nonzero exit for failure/zero.

## Core owned by root
- `Session` record: Token, ExpiresAt(DateTimeOffset), LoginName, Role, AccountId.
- `Identity` record: AccountId, LoginName, Role.
- `OptionItem` record: Id, Label (strings).
- `Page<T>` record: Items(IReadOnlyList<T>), HasMore(bool), NextCursor(string?).
- `Draft` record: Id, BranchId, State, Version(int), Revision(int), Content(JsonObject), Reviews(IReadOnlyList<JsonObject>), MerchantId/Name(string?), CreatedAt(DateTimeOffset?). Computed Title and MediaIds(IReadOnlyList<string>).
- `RevisionRecord`: Revision(int), CreatedAt(DateTimeOffset), Review(JsonObject?), Content(JsonObject?).
- `DraftFilter`: Query="", MerchantId=null, BranchId=null, State=null, Limit=20. Admin defaults pending_review by omitted state; merchant omit state for all.
- `ApiException`: Status(int?), Code, Message. Network/timeout have null status; never expose server SQL/HTML errors.
- `WriteIntent`: immutable Method, Segments(IReadOnlyList<string>), Body(string), Key(string). Factory `WriteIntent.New(method, string[] segments, JsonObject body)` snapshots JSON at creation and creates fresh key.
- `CatalogIntents.CreateDraft(branchId,content)`, `.UpdateDraft(id,version,content)`, `.SubmitDraft(id,version)`, `.WithdrawDraft(id,version)`, `.DecideDraft(id,decision,reason,version,revision)` => WriteIntent.
- `UploadIntent(byte[] bytes,string contentType,string branchId)` immutable defensive bytes(ReadOnlyMemory<byte>), ContentType, BranchId, Key.
- `ICatalogApi : IDisposable` and `CatalogApi(Uri baseUri)` with BaseUri property. Async methods below have no cancellation parameters initially, no automatic retries.

```text
Task<Session> LoginAsync(string name,string password)
Task<Identity> MeAsync(string token)
Task LogoutAsync(string token)
Task<Page<OptionItem>> GetMerchantBranchesAsync(string token,string q="",string? cursor=null)
Task<Page<OptionItem>> GetMerchantsAsync(string token,string q="",string? cursor=null)
Task<Page<OptionItem>> GetAdminBranchesAsync(string token,string merchantId,string q="",string? cursor=null)
Task<Page<Draft>> ListDraftsAsync(string token,string role,DraftFilter filter,string? cursor=null)
Task<Draft> GetDraftAsync(string token,string role,string id)
Task<byte[]> GetImageAsync(string token,string role,string assetId)
Task<Page<RevisionRecord>> GetRevisionsAsync(string token,string role,string id,string? cursor=null)
Task<RevisionRecord> GetRevisionAsync(string token,string role,string id,int revision)
Task<JsonObject> CompareAsync(string token,string role,string id,int from,int to)
Task<Draft> SendDraftAsync(string token,WriteIntent intent)
Task<string> UploadImageAsync(string token,UploadIntent intent)
```

- `SessionStamp` record(Session Session,long Generation).
- `SessionGuard(ICatalogApi api,string requiredRole,TimeSpan? heartbeat=null)` owns auth state, expiry/heartbeat, event `Changed`. Properties Api, RequiredRole, Current(Session?), Generation(long), IsSuspended, IsBusy, IsActive, Error(string?). Methods `Task<bool> LoginAsync(name,password)`, `Task LogoutAsync()`, `void Suspend()`, `Task<bool> ResumeAsync()`, `Task<bool> RevalidateAsync()`, `SessionStamp? Capture()`, `bool IsCurrent(SessionStamp stamp)`, `bool HandleDenied(Exception failure,SessionStamp stamp)` and `Dispose()`.
- Current Session object retained during suspension (identity reference unchanged), generation increments on every suspension; logout/401/403/expiry clears it. Resume stays covered until current role/account validated. Viewmodels preserve pending intent only while identical owner Session remains; late failures cannot affect a new owner.
- Construct SessionGuard on the WPF DispatcherSynchronizationContext and access state-changing methods on that thread. It explicitly rejects missing context or cross-thread mutations; timers post back to that owner. Native app factories initialize the dispatcher context when needed. A separate expiry timer purges at ExpiresAt, independent of heartbeat cadence.

## UI owned by root
- `ObservableObject`: INotifyPropertyChanged, protected Set(ref field,value,[CallerMemberName]name), protected Raise(params string[] names).
- `RelayCommand(Action execute,Func<bool>? canExecute=null)` and `AsyncCommand(Func<Task> execute,Func<bool>? canExecute=null)`, ICommand, `Refresh()`.
- `ImageUtil.FromBytes(byte[])` => frozen BitmapSource, bounded decode, no disk cache.
- Theme.xaml resource dictionary; brushes BrandRed/Ink/Canvas/Muted and default Button/TextBox/PasswordBox/ComboBox/ListBox styles; logo resource pack URI `/Maqtoop.Desktop.UI;component/Assets/Logo.png`.

## App ownership and required public test seams
Admin owner creates AdminViewModel(SessionGuard guard), MainWindow(AdminViewModel? viewModel=null). Merchant owner creates MerchantViewModel(SessionGuard guard), MainWindow(MerchantViewModel? viewModel=null). Both expose Guard and public Task login/list/open/action methods in addition to bound ICommand. Publish exact method names to root before tests.

Normal App entry reads MAQTOOP_API_URL or uses loopback3000, validates URI, never reads runtime/credentials nor auto logs in. Tests alone read private synthetic runtime. No approve API or sale controls. Shared auth does not replace backend authorization. All UI state updates and guard events must be marshaled to WPF Dispatcher; no hidden cross-thread exception suppression.
