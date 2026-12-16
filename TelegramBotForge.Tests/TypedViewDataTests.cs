using TelegramBotForge.Controllers;
using TelegramBotForge.Results;
using TelegramBotForge.Views;
using Message = TelegramBotForge.Views.Message;

namespace TelegramBotForge.Tests;

public sealed record TypedPaidUntil(DateTimeOffset? Value);

public sealed record TypedAccount(string Name);

public sealed class TypedViewDataView : View
{
    public Message Paid() => Message().Paragraph(ViewData.Get<TypedPaidUntil>().Value?.ToString("yyyy-MM-dd") ?? "never");
}

public sealed class TypedViewDataController(TypedViewDataView view) : BotController
{
    [Command("typed_view_data_paid")]
    public IBotResult Paid()
    {
        DateTime paidUntil = new(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        ViewData.Set(new TypedPaidUntil(paidUntil));
        return Reply(view.Paid());
    }
}

public sealed class TypedViewDataTests
{
    [Fact]
    public void Typed_values_are_keyed_by_exact_static_type_and_independent_of_string_keys()
    {
        var data = new ViewData();
        var plans = new List<int> { 1 };
        data.Set<IReadOnlyList<int>>(plans);
        data.Set("plans", "string key");
        Assert.Same(plans, data.Get<IReadOnlyList<int>>());
        Assert.False(data.TryGet<List<int>>(out _));
        Assert.False(data.Has<IEnumerable<int>>());
        Assert.Equal("string key", data.Get<string>("plans"));
        Assert.False(data.Has<string>());

        data.Set(new TypedAccount("first"));
        data.Set(new TypedAccount("second"));
        Assert.Equal("second", data.Get<TypedAccount>().Name);
        Assert.True(data.TryGet<TypedAccount>(out var account));
        Assert.Equal("second", account.Name);
    }

    [Fact]
    public void Null_values_are_stored_and_returned_for_their_type()
    {
        var data = new ViewData();
        data.Set<TypedAccount?>(null);
        Assert.True(data.Has<TypedAccount?>());
        Assert.Null(data.Get<TypedAccount?>());
        data.Set<DateTimeOffset?>(null);
        Assert.Null(data.Get<DateTimeOffset?>());
        Assert.False(data.Has<DateTimeOffset>());
    }

    [Fact]
    public void Records_convert_at_compile_time_instead_of_failing_in_the_view()
    {
        var data = new ViewData();
        DateTime paid = new(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        data.Set(new TypedPaidUntil(paid));
        Assert.Equal(new DateTimeOffset(paid), data.Get<TypedPaidUntil>().Value);
        Assert.False(data.Has<DateTimeOffset?>());
    }

    [Fact]
    public void Missing_value_names_the_type()
    {
        var error = Assert.Throws<KeyNotFoundException>(() => new ViewData().Get<TypedAccount>());
        Assert.Contains(typeof(TypedAccount).FullName!, error.Message);
    }

    [Fact]
    public async Task Typed_value_reaches_the_view_through_a_record()
    {
        await using var bot = TestBot.Create();
        var reply = await bot.PrivateChat().SendText("/typed_view_data_paid");
        Assert.Equal("2027-01-02", reply.Text);
    }

    [Fact]
    public void Missing_value_names_the_view_screen_that_read_it()
    {
        var data = new ViewData();
        var error = Assert.Throws<KeyNotFoundException>(() => TypedViewDataReader.Card(data));
        Assert.Contains(nameof(TypedAccount), error.Message);
        Assert.Contains("TypedViewDataReader.Card", error.Message);
    }
}

public sealed class TypedViewDataReader : View
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static string Card(ViewData data) => data.Get<TypedAccount>().Name;
}
