global using ReactiveUI;
global using System.Windows.Input;
global using System.Reactive.Linq;
global using Assistant.ViewModels;
global using Assistant.Services;
using System.Runtime.CompilerServices;

namespace Assistant.ViewModels;

public abstract class ViewModelBase : ReactiveObject
{
    protected void Set<T>(ref T storage, T value, [CallerMemberName] string? name = null) =>
        this.RaiseAndSetIfChanged(ref storage, value, name);

    protected void Notify(params string[] properties)
    {
        foreach (var name in properties) this.RaisePropertyChanged(name);
    }
}
