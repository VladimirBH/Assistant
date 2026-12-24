using Microsoft.Extensions.DependencyInjection;

namespace Assistant;

// An Android activity can pause for a browser login and later resume with the same scope.
public sealed class WorkspaceLifetime : IDisposable
{
    readonly IServiceScope scope;
    bool disposed;
    public Workspace View { get; }

    public WorkspaceLifetime(IServiceScopeFactory factory)
    {
        scope = factory.CreateScope();
        try
        {
            View = scope.ServiceProvider.GetRequiredService<Workspace>();
            View.DataContext = scope.ServiceProvider.GetRequiredService<WorkspaceViewModel>();
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        View.DataContext = null;
        scope.Dispose();
    }
}
