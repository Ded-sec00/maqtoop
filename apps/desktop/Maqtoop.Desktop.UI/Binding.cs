using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Maqtoop.Desktop.UI;
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    { if (EqualityComparer<T>.Default.Equals(field,value)) return false; field=value; Raise(name!); return true; }
    protected void Raise(params string[] names) { foreach(var name in names) PropertyChanged?.Invoke(this,new(name)); }
}
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) execute(); }
    public void Refresh() => CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
public sealed class AsyncCommand(Func<Task> execute, Func<bool>? canExecute = null) : ICommand
{
    private bool running;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !running && (canExecute?.Invoke() ?? true);
    public async void Execute(object? parameter)
    { if (!CanExecute(parameter)) return; running=true; Refresh(); try { await execute(); } finally { running=false; Refresh(); } }
    public void Refresh() => CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
