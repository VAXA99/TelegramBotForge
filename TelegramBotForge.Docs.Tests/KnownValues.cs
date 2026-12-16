using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TelegramBotForge.Docs.Tests;

// Values that doc blocks use by their usual names without declaring them. A block's own declaration hides them.
public static class KnownValues
{
    public static TelegramBotBuilder bot = null!;
    public static IServiceCollection services = null!;
    public static IConfiguration configuration = null!;
    public static WebApplicationBuilder builder = null!;
    public static WebApplication app = null!;
    public static CancellationToken ct;
    public static BotContext context = null!;
    public static IServiceProvider serviceProvider = null!;
    public static Results.IBotMessageSender sender = null!;
    public static Broadcasting.IBotBroadcaster broadcaster = null!;
    public static ILogger logger = null!;
    public static long chatId;
    public static int messageId;
    public static Samples.AnyView view = null!;
}
