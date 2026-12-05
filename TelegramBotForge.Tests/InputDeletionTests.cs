using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;
using TelegramBotForge.Results;
using TelegramBotForge.Testing;

namespace TelegramBotForge.Tests;

public sealed class InputDeletionTests
{
    [Theory]
    [InlineData("text")]
    [InlineData("location")]
    [InlineData("contact")]
    [InlineData("photo")]
    public async Task Deletes_the_original_message_for_supported_input(string kind)
    {
        var input = Incoming(11);
        switch (kind)
        {
            case "text": input.Text = "Processed"; break;
            case "location": input.Location = new Location { Latitude = 1, Longitude = 2 }; break;
            case "contact": input.Contact = new Contact { FirstName = "User", PhoneNumber = "+123" }; break;
            case "photo": input.Photo = [new PhotoSize { FileId = "photo", FileUniqueId = "photo", Width = 1, Height = 1 }]; break;
        }
        using var operation = new Operation(new Update { Message = input });
        await operation.Execute(new SendText("Saved").DeleteInput());

        var deleted = Assert.Single(operation.Bot.RequestsOf<DeleteMessageRequest>());
        Assert.Equal(11, deleted.MessageId);
        Assert.Equal(42, deleted.ChatId.Identifier);
        Assert.Single(operation.Context.Deliveries);
        Assert.Equal("Saved", Assert.Single(operation.Bot.MessagesIn(42)).Text);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task Default_album_selection_deletes_every_source_message(InputDeletionTiming when)
    {
        using var operation = new Operation(album: [Incoming(11), Incoming(12), Incoming(13)]);
        await operation.Execute(new SendText("Album saved").DeleteInput(when: when));
        Assert.Equal(new[] { 11, 12, 13 }, operation.DeletedIds);
    }

    [Fact]
    public async Task Explicit_selection_is_snapshotted_deduplicated_and_can_process_only_part_of_an_album()
    {
        using var operation = new Operation(album: [Incoming(11), Incoming(12), Incoming(13)]);
        var processed = new List<int> { 13, 11, 13 };
        var result = new SendText("Selected saved").DeleteInput(messageIds: processed);
        Assert.Empty(operation.Bot.Requests);
        processed.Clear();
        processed.Add(999);
        await operation.Execute(result);
        Assert.Equal(new[] { 13, 11 }, operation.DeletedIds);
    }

    [Fact]
    public async Task Selection_is_fixed_before_the_response_can_change_the_context_input()
    {
        using var operation = new Operation(album: [Incoming(11), Incoming(12)]);
        operation.Bot.Handle<SendMessageRequest>(_ =>
        {
            operation.Context.AlbumMessages = [Incoming(99)];
            operation.Context.Update.Message = Incoming(99);
            return null;
        });
        await operation.Execute(new SendText("Saved").DeleteInput());
        Assert.Equal(new[] { 11, 12 }, operation.DeletedIds);
    }

    [Fact]
    public async Task Empty_selection_only_executes_the_response()
    {
        using var operation = new Operation();
        await operation.Execute(new SendText("Saved").DeleteInput(messageIds: []));
        Assert.Empty(operation.DeletedIds);
        Assert.Single(operation.Bot.RequestsOf<SendMessageRequest>());
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task All_explicit_ids_are_validated_before_any_response_or_deletion(InputDeletionTiming when)
    {
        using var operation = new Operation(album: [Incoming(11), Incoming(12)]);
        var result = new SendText("Must not send").DeleteInput(messageIds: [11, 999], when: when);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => operation.Execute(result));
        Assert.Equal("messageIds", error.ParamName);
        Assert.Empty(operation.Bot.Requests);
        Assert.Empty(operation.Context.Deliveries);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Nonpositive_ids_are_invalid(int messageId)
    {
        using var operation = new Operation();
        await Assert.ThrowsAsync<ArgumentException>(() => operation.Execute(((IBotResult?)null).DeleteInput(messageIds: [messageId])));
        Assert.Empty(operation.Bot.Requests);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task Null_response_only_deletes_input_without_creating_receipts_or_notifying_observers(InputDeletionTiming when)
    {
        using var operation = new Operation();
        IBotResult? response = null;
        var observed = 0;
        var released = 0;
        var result = response.DeleteInput(when: when)
            .OnDelivered((_, _) => { observed++; return Task.CompletedTask; })
            .Finally(() => released++);
        await operation.Execute(result);
        Assert.Equal(new[] { 11 }, operation.DeletedIds);
        Assert.Empty(operation.Bot.RequestsOf<SendMessageRequest>());
        Assert.Empty(operation.Context.Deliveries);
        Assert.Equal(0, observed);
        Assert.Equal(1, released);
    }

    [Theory]
    [InlineData("callback")]
    [InlineData("edited")]
    [InlineData("inline")]
    [InlineData("empty")]
    [InlineData("bot")]
    public async Task Unsupported_updates_and_bot_messages_are_not_deleted(string kind)
    {
        var message = Incoming(11);
        message.From!.IsBot = true;
        var update = kind switch
        {
            "callback" => new Update { CallbackQuery = new CallbackQuery { Id = "callback", From = new User { Id = 7, FirstName = "User" }, Message = message } },
            "edited" => new Update { EditedMessage = message },
            "inline" => new Update { InlineQuery = new InlineQuery { Id = "inline", From = new User { Id = 7, FirstName = "User" }, Query = "query" } },
            "bot" => new Update { Message = message },
            _ => new Update()
        };
        using var operation = new Operation(update);
        await operation.Execute(((IBotResult?)null).DeleteInput());
        Assert.Empty(operation.Bot.Requests);
        await Assert.ThrowsAsync<ArgumentException>(() => operation.Execute(new SendText("Must not send").DeleteInput(messageIds: [11])));
        Assert.Empty(operation.Bot.Requests);
    }

    [Fact]
    public async Task Callback_response_preserves_the_editor_and_ordinary_DeleteMessage_keeps_its_original_behavior()
    {
        using var operation = new Operation();
        await operation.Execute(new SendText("Editor"));
        var editor = Assert.Single(operation.Bot.MessagesIn(42));
        operation.Context.Update.Message = null;
        operation.Context.Update.CallbackQuery = new CallbackQuery { Id = "callback", From = new User { Id = 7, FirstName = "User" }, Message = editor };
        operation.Bot.ClearRequests();

        await operation.Execute(new SendText("Response").DeleteInput());
        Assert.Empty(operation.DeletedIds);
        Assert.Contains(operation.Bot.MessagesIn(42), message => message.Id == editor.Id);

        await operation.Execute(new DeleteMessage());
        Assert.Equal(new[] { editor.Id }, operation.DeletedIds);
        Assert.DoesNotContain(operation.Bot.MessagesIn(42), message => message.Id == editor.Id);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task Timing_wraps_the_entire_sequence_including_its_inner_finalizer(InputDeletionTiming when)
    {
        using var operation = new Operation();
        var order = new List<string>();
        var observed = new List<MessageDelivery>();
        operation.Bot.Handle<SendMessageRequest>(request => { order.Add(request.Text); return null; });
        operation.Bot.Handle<DeleteMessageRequest>(_ => { order.Add("delete"); return null; });
        var result = new SendText("first").Then(new SendText("second"))
            .OnDelivered((receipt, _) => { observed.Add(receipt); order.Add("delivered"); return Task.CompletedTask; })
            .Finally(() => order.Add("inner finished"))
            .DeleteInput(when: when)
            .Finally(() => order.Add("outer finished"));
        await operation.Execute(result);

        var response = new[] { "first", "delivered", "second", "delivered", "inner finished" };
        Assert.Equal(when == InputDeletionTiming.AfterResponse
            ? [.. response, "delete", "outer finished"] : new[] { "delete" }.Concat(response).Append("outer finished"), order);
        Assert.Equal(operation.Context.Deliveries, observed);
        Assert.Equal(2, observed.Count);
    }

    [Theory]
    [InlineData("send")]
    [InlineData("observer")]
    [InlineData("finalizer")]
    [InlineData("cancel")]
    public async Task AfterResponse_keeps_input_when_any_part_of_the_nested_result_fails(string failure)
    {
        using var operation = new Operation();
        var error = new InvalidOperationException("response failed");
        IBotResult response = new SendText("Response");
        if (failure == "send") operation.Bot.Handle<SendMessageRequest>(_ => throw error);
        if (failure == "observer") response = response.OnDelivered((_, _) => throw error);
        if (failure == "finalizer") response = response.Finally((Action)(() => throw error));
        if (failure == "cancel") response = response.OnDelivered((_, _) => Task.FromCanceled(new CancellationToken(true)));

        await Assert.ThrowsAnyAsync<Exception>(() => operation.Execute(response.DeleteInput()));
        Assert.Empty(operation.DeletedIds);
        Assert.Single(operation.Bot.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task A_failed_later_response_keeps_input_and_preserves_the_original_send_error_and_earlier_receipt()
    {
        using var operation = new Operation();
        var failure = new ApiRequestException("send failed", 500);
        operation.Bot.Handle<SendMessageRequest>(request => request.Text == "second" ? throw failure : null);
        var result = new SendText("first").Then(new SendText("second")).DeleteInput();
        var error = await Assert.ThrowsAsync<ApiRequestException>(() => operation.Execute(result));
        Assert.Same(failure, error);
        Assert.Single(operation.Context.Deliveries);
        Assert.Empty(operation.DeletedIds);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task A_missing_message_is_already_deleted_and_does_not_stop_the_response(InputDeletionTiming when)
    {
        using var operation = new Operation();
        operation.Bot.Handle<DeleteMessageRequest>(_ => throw new ApiRequestException("Bad Request: message to delete not found", 400));
        await operation.Execute(new SendText("Saved").DeleteInput(when: when));
        Assert.Single(operation.DeletedIds);
        Assert.Single(operation.Context.Deliveries);
    }

    [Theory]
    [InlineData("Bad Request: message can't be deleted", 400)]
    [InlineData("Forbidden", 403)]
    [InlineData("message to delete not found", 500)]
    public async Task Other_deletion_errors_are_not_ignored_and_BeforeResponse_does_not_send(string message, int code)
    {
        using var operation = new Operation();
        var failure = new ApiRequestException(message, code);
        operation.Bot.Handle<DeleteMessageRequest>(_ => throw failure);
        var error = await Assert.ThrowsAsync<ApiRequestException>(() => operation.Execute(new SendText("Must not send")
            .DeleteInput(when: InputDeletionTiming.BeforeResponse)));
        Assert.Same(failure, error);
        Assert.Empty(operation.Bot.RequestsOf<SendMessageRequest>());
        Assert.Empty(operation.Context.Deliveries);
    }

    [Fact]
    public async Task Deletion_failure_after_delivery_keeps_the_receipt_and_releases_an_outer_resource_without_resending()
    {
        using var operation = new Operation();
        var order = new List<string>();
        var failure = new ApiRequestException("Bad Request: message can't be deleted", 400);
        operation.Bot.Handle<SendMessageRequest>(_ => { order.Add("response"); return null; });
        operation.Bot.Handle<DeleteMessageRequest>(_ => { order.Add("delete"); throw failure; });
        var observed = new List<MessageDelivery>();
        var result = new SendText("Saved").DeleteInput()
            .OnDelivered((receipt, _) => { observed.Add(receipt); return Task.CompletedTask; })
            .Finally(token =>
            {
                Assert.False(token.IsCancellationRequested);
                order.Add("release");
                return Task.CompletedTask;
            });
        var error = await Assert.ThrowsAsync<MessageDeliveryException>(() => operation.Execute(result));
        Assert.Same(Assert.Single(operation.Context.Deliveries), error.Delivery);
        Assert.Same(error.Delivery, Assert.Single(observed));
        Assert.Contains(failure, error.Flatten().InnerExceptions);
        Assert.Equal(new[] { "response", "delete", "release" }, order);
        Assert.Single(operation.Bot.RequestsOf<SendMessageRequest>());
    }

    [Fact]
    public async Task Null_response_deletion_errors_do_not_reuse_an_earlier_execution_receipt()
    {
        using var operation = new Operation();
        await operation.Execute(new SendText("Earlier response"));
        var failure = new ApiRequestException("Forbidden", 403);
        operation.Bot.Handle<DeleteMessageRequest>(_ => throw failure);
        var error = await Assert.ThrowsAsync<ApiRequestException>(() => operation.Execute(((IBotResult?)null).DeleteInput()));
        Assert.Same(failure, error);
        Assert.Single(operation.Context.Deliveries);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task Precancelled_execution_does_not_send_or_delete_and_still_finalizes(InputDeletionTiming when)
    {
        using var operation = new Operation();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var released = false;
        var result = new SendText("Response").DeleteInput(when: when).Finally(() => released = true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.Execute(result, cancellation.Token));
        Assert.Empty(operation.Bot.Requests);
        Assert.True(released);
    }

    [Fact]
    public async Task Cancellation_during_response_keeps_input_in_AfterResponse()
    {
        using var operation = new Operation();
        using var cancellation = new CancellationTokenSource();
        operation.Bot.Handle<SendMessageRequest>(_ => { cancellation.Cancel(); throw new OperationCanceledException(cancellation.Token); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.Execute(new SendText("Response").DeleteInput(), cancellation.Token));
        Assert.Empty(operation.DeletedIds);
        Assert.Empty(operation.Context.Deliveries);
    }

    [Theory]
    [InlineData(InputDeletionTiming.AfterResponse)]
    [InlineData(InputDeletionTiming.BeforeResponse)]
    public async Task Deletion_uses_the_execution_token_and_stops_an_album_when_cancelled(InputDeletionTiming when)
    {
        using var operation = new Operation(album: [Incoming(11), Incoming(12)]);
        using var cancellation = new CancellationTokenSource();
        operation.Bot.Handle<DeleteMessageRequest>(_ => { cancellation.Cancel(); return null; });
        var result = new SendText("Response").DeleteInput(when: when);
        if (when == InputDeletionTiming.BeforeResponse)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.Execute(result, cancellation.Token));
        else
        {
            var error = await Assert.ThrowsAsync<MessageDeliveryException>(() => operation.Execute(result, cancellation.Token));
            Assert.Contains(error.Flatten().InnerExceptions, exception => exception is OperationCanceledException);
            Assert.Same(Assert.Single(operation.Context.Deliveries), error.Delivery);
        }
        Assert.Equal(new[] { 11 }, operation.DeletedIds);
        Assert.Equal(when == InputDeletionTiming.BeforeResponse ? 0 : 1, operation.Bot.RequestsOf<SendMessageRequest>().Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteAfter_schedules_only_real_responses_and_input_deletion_does_not_notify_observers(bool expireOutside)
    {
        using var operation = new Operation();
        var scheduler = operation.Services.GetRequiredService<MessageDeletionScheduler>();
        var expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Bot.Handle<DeleteMessageRequest>(request =>
        {
            if (request.MessageId != 11) expired.TrySetResult();
            return null;
        });
        var observed = 0;
        IBotResult response = new SendText("Response");
        var result = expireOutside ? response.DeleteInput().DeleteAfter(TimeSpan.Zero) : response.DeleteAfter(TimeSpan.Zero).DeleteInput();
        result = result.OnDelivered((_, _) => { observed++; return Task.CompletedTask; });
        await operation.Execute(result);
        Assert.Equal(new[] { 11 }, operation.DeletedIds);

        await scheduler.StartAsync(CancellationToken.None);
        try { await expired.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { await scheduler.StopAsync(CancellationToken.None); }
        var receipt = Assert.Single(operation.Context.Deliveries);
        Assert.Equal(new[] { 11, receipt.PrimaryMessageId }, operation.DeletedIds);
        Assert.Equal(1, observed);
    }

    [Fact]
    public async Task Common_executor_unwraps_input_deletion_before_calling_a_custom_result_executor()
    {
        using var operation = new Operation();
        var executed = false;
        var response = new CustomDeliveryResult();
        await ResultLifecycleExtensions.ExecuteAsync(operation.Context, response.DeleteInput(), (_, result, _) =>
        {
            Assert.Same(response, result);
            executed = true;
            return Task.CompletedTask;
        }, CancellationToken.None);
        Assert.True(executed);
        Assert.Equal(new[] { 11 }, operation.DeletedIds);
        Assert.Empty(operation.Context.Deliveries);
    }

    [Fact]
    public void Invalid_timing_is_rejected_when_describing_the_result()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SendText("Response").DeleteInput(when: (InputDeletionTiming)99));
    }

    private static Message Incoming(int messageId) => new()
    {
        Id = messageId,
        Chat = new Chat { Id = 42 },
        From = new User { Id = 7, FirstName = "User" },
        Text = "Input"
    };

    private sealed class Operation : IDisposable
    {
        internal FakeTelegramBotClient Bot { get; } = new();
        internal ServiceProvider Services { get; }
        internal BotContext Context { get; }
        internal int[] DeletedIds => Bot.RequestsOf<DeleteMessageRequest>().Select(request => request.MessageId).ToArray();

        internal Operation(Update? update = null, IReadOnlyList<Message>? album = null)
        {
            Services = new ServiceCollection().AddSingleton(new MessageDeletionScheduler(Bot, TimeProvider.System,
                NullLogger<MessageDeletionScheduler>.Instance)).BuildServiceProvider();
            Context = new BotContext(update ?? new Update { Message = album?.FirstOrDefault() ?? Incoming(11) }, Bot,
                Services, CancellationToken.None) { AlbumMessages = album };
        }

        internal Task Execute(IBotResult result, CancellationToken ct = default) => new TelegramResultExecutor().ExecuteAsync(Context, result, ct);
        public void Dispose() => Services.Dispose();
    }
}
