using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Results;
using TelegramBotForge.Views;

namespace TelegramBotForge.Notifications;

/// <summary>Prepares notification data; returns one deferred Notify result or null to skip the job.</summary>
public abstract class NotificationController
{
    private BotContext? _context;
    public BotContext Context
    {
        get => _context ?? throw new InvalidOperationException("This notification controller has not been initialized for a notification attempt.");
        internal set => _context = value;
    }
    protected ViewData ViewData => Context.Services.GetRequiredService<ViewData>();
    internal int NotifyCount { get; private set; }

    protected IBotResult Notify(long chatId, Func<Message> screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return Create(chatId, () => ValueTask.FromResult(screen()));
    }
    protected IBotResult Notify(long chatId, Func<Task<Message>> screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return Create(chatId, () => new ValueTask<Message>(screen()));
    }
    protected IBotResult Notify(long chatId, Func<ValueTask<Message>> screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return Create(chatId, screen);
    }
    private IBotResult Create(long chatId, Func<ValueTask<Message>> screen)
    {
        if (++NotifyCount != 1)
            throw new InvalidOperationException("A notification attempt supports exactly one Notify and one recipient.");
        return new NotificationResult(this, chatId, screen);
    }
}

internal sealed record NotificationResult(NotificationController Owner, long ChatId, Func<ValueTask<Message>> Screen) : IBotResult;
