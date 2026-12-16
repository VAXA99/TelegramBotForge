namespace TelegramBotForge.Controllers;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
public sealed class TimeoutAttribute : Attribute
{
    /// <summary>Limits the action, with its filters, validators and loaders, to this many seconds. Running out throws <see cref="System.TimeoutException"/>.</summary>
    public TimeoutAttribute(double seconds)
    {
        if (!(seconds > 0) || double.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The timeout must be a positive number of seconds.");
        Seconds = seconds;
    }

    /// <summary>Gets the limit in seconds.</summary>
    public double Seconds { get; }
}
