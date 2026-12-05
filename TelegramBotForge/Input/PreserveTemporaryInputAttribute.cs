namespace TelegramBotForge.Input;

/// <summary>Prevents callback-driven automatic cancellation only. Does not override command policy, expiry, Complete or Cancel.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
public sealed class PreserveTemporaryInputAttribute : Attribute;
