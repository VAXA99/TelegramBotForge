namespace TelegramBotForge;

/// <summary>Owns explicitly registered resources until the current bot operation and its awaited result lifecycle finish.</summary>
public interface IBotOperationLifetime
{
    /// <summary>Transfers disposal ownership of an IDisposable or IAsyncDisposable. Duplicate instances are ignored by reference.</summary>
    /// <remarks>Register immediately after acquisition. Do not also use using, dispose manually, or register a resource owned by DI.</remarks>
    void RegisterForDispose(object resource);
}
