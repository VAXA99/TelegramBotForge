using Microsoft.Extensions.DependencyInjection;
using TelegramBotForge;
using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Validation;
using TelegramBotForge.Views;

namespace GamarjobaVPN.Example;

public sealed record Device(long Id, long Version, string Name);
public sealed record RenameAttempt(long DeviceId, long Version, Guid OperationId);

public interface IDevices
{
    Task<Device?> GetCurrentCardAsync(long ownerId, long deviceId, int cardMessageId, CancellationToken ct);
    Task<Device> RenameOnceAsync(long ownerId, long deviceId, long expectedVersion, Guid operationId, string name, CancellationToken ct);
}

public sealed class RenameAdmission
{
    public Device? Device { get; set; }
}

public sealed class DeviceOwnerValidator(IDevices devices, RenameAdmission admission) : IInputValidator<long>
{
    public async ValueTask<ValidationCheck> ValidateAsync(long deviceId, BotContext context, CancellationToken ct)
    {
        admission.Device = context.UserId is { } owner && context.CallbackQuery?.Message is { Id: > 0 } card
            ? await devices.GetCurrentCardAsync(owner, deviceId, card.Id, ct) : null;
        return admission.Device is not null ? ValidationCheck.Success() : ValidationCheck.Failure("Device.Unavailable");
    }
}

public sealed class DeviceVersionValidator(RenameAdmission admission) : IInputValidator<long>
{
    public ValueTask<ValidationCheck> ValidateAsync(long version, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(admission.Device?.Version == version
            ? ValidationCheck.Success() : ValidationCheck.Failure("Device.Outdated"));
}

public sealed class DeviceNameValidator : IInputValidator<string>
{
    public ValueTask<ValidationCheck> ValidateAsync(string name, BotContext context, CancellationToken ct) =>
        ValueTask.FromResult(name.Trim().Length is >= 1 and <= 40
            ? ValidationCheck.Success() : ValidationCheck.Failure("Device.NameLength"));
}

public enum RenameStep { Name }

[RequirePrivateChat]
[Flow("device_rename", typeof(RenameStep), Start = RenameStep.Name, ManageMessages = true)]
[UpdateMapping("device:")]
[DeleteInput(DeleteInputOn.Always)]
public sealed class RenameDeviceController(IDevices devices, DeviceView view) : FlowController
{
    [Callback("{deviceId:long}:rename:{version:long}"), ClearState]
    [OnValidationFailure(ValidationFeedback.Alert)]
    public Task<IBotResult?> Open(
        [ValidateWith(typeof(DeviceOwnerValidator), Order = 0)] long deviceId,
        [ValidateWith(typeof(DeviceVersionValidator), Order = 1)] long version,
        BotContext context, CancellationToken ct)
    {
        State.Set("rename.attempt", new RenameAttempt(deviceId, version, Guid.NewGuid()));
        return Started(context, ct);
    }

    [Step(RenameStep.Name, Complete = true), Text]
    public async Task Rename([FromInput, ValidateWith(typeof(DeviceNameValidator))] string name, CancellationToken ct)
    {
        var attempt = State.Get<RenameAttempt>("rename.attempt")!;
        var updated = await devices.RenameOnceAsync(Context.UserId!.Value, attempt.DeviceId, attempt.Version,
            attempt.OperationId, name.Trim(), ct);
        State.Set("rename.updated", updated);
    }

    public override Task<IBotResult?> Completed(BotContext context, CancellationToken ct)
    {
        var updated = State.Get<Device>("rename.updated")!;
        State.Remove("rename.attempt");
        State.Remove("rename.updated");
        return Task.FromResult<IBotResult?>(EditOrigin(view.Card(updated)));
    }
}

public sealed class DeviceView : View
{
    public Message Card(Device device) => Message().Heading(device.Name)
        .Row(Buttons.Action("Rename", RenameDeviceRoutes.Open(deviceId: device.Id, version: device.Version)));

    [StepScreen(RenameStep.Name)]
    public Message Prompt() => Message().Paragraph("Send a new device name (1–40 characters).")
        .Row(FlowButtons.Cancel("Cancel"));
}

public static class RenameRegistration
{
    public static void AddDeviceRename(this IServiceCollection services)
    {
        services.AddScoped<RenameAdmission>();
        services.AddScoped<DeviceOwnerValidator>();
        services.AddScoped<DeviceVersionValidator>();
        services.AddScoped<DeviceNameValidator>();
    }
}
