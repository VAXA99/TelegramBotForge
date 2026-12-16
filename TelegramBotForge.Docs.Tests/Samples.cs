using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge.Controllers;
using TelegramBotForge.Hosting;
using TelegramBotForge.Middleware;
using TelegramBotForge.Notifications;
using TelegramBotForge.Payments;
using TelegramBotForge.Results;
using TelegramBotForge.State;
using TelegramBotForge.Users;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

namespace TelegramBotForge.Docs.Tests.Samples;

// The reader's own types that several pages use. They are real where a block derives from them, creates them or
// needs their members typed (lambdas, attributes, generic constraints); the rest are dynamic (SnippetBase.ReaderTypes).

public sealed record Device(int Id, string Name, long OwnerId);

public sealed record DeviceList(IReadOnlyList<Device> Items);

public sealed record OwnedDevice(Device Device)
{
    public int Id => Device.Id;
    public string Name => Device.Name;
}

public sealed record AppUser(long Id, string? Language);

public sealed record Account(long Id, string Name);

public interface IUsers
{
    Task<(AppUser User, bool Created)> GetOrCreateAsync(long id, CancellationToken ct);
    Task<AppUser?> FindAsync(long id, CancellationToken ct);
}

public enum Platform { Android, Ios }

public enum DeviceStep { Platform, Name }

public enum RenameStep { Name }

public enum Signup { Name, Age }

public static class Emojis
{
    public static readonly BotEmoji Back = new("5352759161945867747", "⬅️");
    public static readonly BotEmoji Star = new("5368324170671202286", "⭐");
    public static readonly BotEmoji Phone = new("5372981976804366741", "📱");
    public static readonly BotEmoji Arrow = new("5373141891321699086", "➡️");
    public static readonly BotEmoji Pencil = new("5395444784611480792", "✏️");
}

public sealed class StringCheck : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class AgeCheck : IInputValidator<int>
{
    public ValueTask<ValidationCheck> ValidateAsync(int value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class NameCheck : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class DeviceNameCheck : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class NotEmpty : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class UniqueName : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class PlanAvailable : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string value, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(ValidationCheck.Success());
}

public sealed class UserResolver : IBotUserResolver<AppUser>
{
    public Task<ResolvedUser<AppUser>?> ResolveAsync(BotContext context, CancellationToken ct) =>
        Task.FromResult<ResolvedUser<AppUser>?>(null);
}

public sealed class AuditMiddleware : IBotMiddleware
{
    public Task<IBotResult?> InvokeAsync(BotContext context, BotNext next, CancellationToken ct) => next(context, ct);
}

public sealed class SomeController : BotController;

[UpdateMapping("shop:")]
public sealed class ShopController : BotController
{
    [Callback("product:{id:int}")]
    public IBotResult Product(int id) => Reply($"Product {id}");
}

public sealed class StartController : BotController
{
    [Command("start")]
    public IBotResult Start() => Reply("Main menu");
}

public sealed class FakeProfiles;

public sealed class FakePayments;

public sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}

public sealed class RedisStateStorage : IStateStorage
{
    public ValueTask<ChatState?> GetAsync(StateKey key, CancellationToken ct) => ValueTask.FromResult<ChatState?>(null);
    public ValueTask SaveAsync(StateKey key, ChatState state, TimeSpan timeToLive, CancellationToken ct) => ValueTask.CompletedTask;
    public ValueTask RemoveAsync(StateKey key, CancellationToken ct) => ValueTask.CompletedTask;
}

public sealed class RedisConversationLock : IConversationLock
{
    public ValueTask<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct) => throw new NotSupportedException();
}

public sealed class DbProcessedPayments : IProcessedPayments
{
    public ValueTask<bool> TryAddAsync(string chargeId, CancellationToken ct) => ValueTask.FromResult(true);
    public ValueTask RemoveAsync(string chargeId, CancellationToken ct) => ValueTask.CompletedTask;
}

public class AnyView : View
{
    public Message Candidate() => Message();
    public Message Card() => Message();
    public Message Catalog() => Message();
    public Message Done() => Message();
    public Message List() => Message();
    public Message Menu() => Message();
    public Message MenuWithoutPlans() => Message();
    public Message NamePrompt() => Message();
    public Message Pick() => Message();
    public Message Plans() => Message();
    public Message Product() => Message();
    public Message Prompt() => Message();
    public Message Receipt() => Message();
    public Message Renamed() => Message();
    public Message Session() => Message();
    public Message Start() => Message();
}

public sealed class DeviceView : AnyView;

public sealed class FriendsView : AnyView;

public sealed class LikeView : AnyView
{
    public Message Like() => Message();
}

public sealed record Product(int Id, string Name, string Summary, string PhotoId);

public sealed record CatalogPage(int Number);

public sealed record PlanRow(string Code, string Title, string Description, int Price, int Version);

public sealed class AppDb
{
    public IQueryable<PlanRow> Plans { get; } = Array.Empty<PlanRow>().AsQueryable();
}

public static class QueryableSamples
{
    // Stands in for Entity Framework's FirstOrDefaultAsync.
    public static Task<T?> FirstOrDefaultAsync<T>(this IQueryable<T> source, CancellationToken ct) =>
        Task.FromResult(source.FirstOrDefault());
}

public interface ISubscriptions
{
    Task ExtendAsync(long userId, int days, string chargeId, CancellationToken ct);
    Task<IReadOnlyList<long>> EndingTomorrowAsync(CancellationToken ct);
}

public sealed class ServiceException(string code) : Exception
{
    public string Code { get; } = code;
}

public static class Resources
{
    public static System.Resources.ResourceManager ResourceManager { get; } = new("Strings", typeof(Resources).Assembly);
}

public static class ShopRegistration
{
    public static IServiceCollection AddShopBot(this IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration) =>
        services.AddTelegramBot(configuration).Services;
}
