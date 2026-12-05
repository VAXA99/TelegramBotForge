namespace TelegramBotForge.Hosting;

internal sealed class BotOperationLifetime : IBotOperationLifetime
{
    private readonly object _gate = new();
    private readonly List<object> _resources = [];
    private readonly HashSet<object> _registered = new(ReferenceEqualityComparer.Instance);
    private TaskCompletionSource<IReadOnlyList<Exception>>? _completion;
    private bool _active;

    internal void Begin()
    {
        lock (_gate)
        {
            if (_active || _completion is not null)
                throw new InvalidOperationException("This operation lifetime has already started or completed and cannot be reused.");
            _active = true;
        }
    }

    public void RegisterForDispose(object resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (resource is not IDisposable and not IAsyncDisposable)
            throw new ArgumentException("The resource must implement IDisposable or IAsyncDisposable.", nameof(resource));
        lock (_gate)
        {
            if (_completion is not null)
                throw new InvalidOperationException("Cannot register a resource after operation disposal has started.");
            if (!_active)
                throw new InvalidOperationException("Resources can be registered only during an active TelegramBotForge operation.");
            if (_registered.Add(resource)) _resources.Add(resource);
        }
    }

    internal async Task<IReadOnlyList<Exception>> CompleteAsync()
    {
        object[]? resources = null;
        TaskCompletionSource<IReadOnlyList<Exception>> completion;
        lock (_gate)
        {
            if (_completion is null)
            {
                _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                resources = _resources.ToArray();
                _resources.Clear();
                _registered.Clear();
            }
            completion = _completion;
        }
        if (resources is not null)
        {
            var errors = new List<Exception>();
            for (var index = resources.Length - 1; index >= 0; index--)
            {
                try
                {
                    if (resources[index] is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync();
                    else ((IDisposable)resources[index]).Dispose();
                }
                catch (Exception exception) { errors.Add(exception); }
            }
            completion.SetResult(errors.AsReadOnly());
        }
        return await completion.Task;
    }
}
