using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;
using TelegramBotForge.Configurations;
using TelegramBotForge.Results;

namespace TelegramBotForge.Hosting;

internal enum BotOperationMode { IncomingUpdate, BackgroundDelivery }

internal sealed class BotOperation : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;
    private readonly BotOperationLifetime _lifetime;
    private readonly BotOperationMode _mode;
    private bool _closed;

    private BotOperation(AsyncServiceScope scope, BotContext context, BotOperationMode mode)
    {
        _scope = scope;
        Context = context;
        _mode = mode;
        _lifetime = context.Services.GetRequiredService<BotOperationLifetime>();
        if (!ReferenceEquals(_lifetime, context.Services.GetRequiredService<IBotOperationLifetime>()))
            throw new InvalidOperationException("IBotOperationLifetime must use the library's scoped operation registry.");
        _lifetime.Begin();
    }

    internal BotContext Context { get; }

    internal static async ValueTask<BotOperation> OpenAsync(IServiceScopeFactory scopes, BotOperationMode mode,
        CancellationToken ct, Update? update = null, ITelegramBotClient? bot = null, long? chatId = null,
        Func<IServiceProvider, ITelegramBotClient>? botFactory = null, TimeSpan? finalizationTimeout = null)
    {
        if ((mode == BotOperationMode.IncomingUpdate) != (update is not null))
            throw new ArgumentException("Incoming operations require an update; background operations must not impersonate an incoming update.", nameof(update));
        var scope = scopes.CreateAsyncScope();
        try
        {
            var services = scope.ServiceProvider;
            _ = services.GetRequiredService<Views.ViewDefaults>();
            var client = botFactory?.Invoke(services) ?? bot ?? services.GetRequiredService<ITelegramBotClient>();
            var context = new BotContext(update ?? new Update(), client, services, ct)
            {
                BackgroundChatId = chatId,
                FinalizationTimeout = finalizationTimeout ?? services.GetRequiredService<IOptions<TelegramBotConfiguration>>().Value.FinalizationTimeout
            };
            services.GetRequiredService<BotContextScope>().Initialize(context);
            return new BotOperation(scope, context, mode);
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    internal async Task<TResult> RunAsync<TResult>(Func<BotContext, Task<TResult>> execute)
    {
        if (_mode != BotOperationMode.BackgroundDelivery || _closed)
            throw new InvalidOperationException("Only a new background operation can run through this executor.");
        _closed = true;
        TResult result = default!;
        await ResultLifecycleExtensions.WithDeliveryAsync(Context, () => ResultLifecycleExtensions.FinishAsync(
            () => ExecuteAsync(async () => { result = await execute(Context); }),
            _ => _scope.DisposeAsync().AsTask(), Context));
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        if (_closed) return;
        _closed = true;
        try { await CompleteAsync(null, reportFailure: _mode == BotOperationMode.BackgroundDelivery); }
        finally { await _scope.DisposeAsync(); }
    }

    private async Task ExecuteAsync(Func<Task> execute)
    {
        Exception? failure = null;
        try { await execute(); }
        catch (Exception exception) { failure = exception; throw; }
        finally { await CompleteAsync(failure, reportFailure: true); }
    }

    private async Task CompleteAsync(Exception? failure, bool reportFailure)
    {
        var errors = await _lifetime.CompleteAsync();
        if (errors.Count == 0) return;
        var aggregate = new AggregateException("Bot operation resource disposal failed.", errors);
        var delivery = Context.Deliveries.LastOrDefault() ?? (failure as MessageDeliveryException)?.Delivery;
        Context.Services.GetRequiredService<ILogger<BotOperation>>().LogError(aggregate,
            "Bot operation disposal failed for {ResourceErrors} resources; confirmed chat={ChatId}, message={MessageId}. Confirmed deliveries must not be resent",
            errors.Count, delivery?.ChatId, delivery?.PrimaryMessageId);
        if (failure is not null) failure.Data["TelegramBotForge.DisposalErrors"] = aggregate;
        if (!reportFailure)
        {
            Logging.UpdateTrace.MarkFailed();
            return;
        }
        if (failure is not null) return;
        if (delivery is not null) throw new MessageDeliveryException(delivery, errors);
        throw aggregate;
    }
}
