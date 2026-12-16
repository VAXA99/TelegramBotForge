using System.Runtime.CompilerServices;
using TelegramBotForge.Hosting;

namespace TelegramBotForge.Views;

/// <summary>
/// Scoped message factory with the current update context and prepared screen data.
/// Controllers call its methods directly and choose Reply or Edit for the returned Message.
/// </summary>
/// <example>
/// <code>
/// public sealed class MainMenuView : View
/// {
///     public Message Start() => Message().Heading("Welcome!")
///         .Row(Buttons.Callback("Register", "register"));
/// }
/// </code>
/// </example>
public abstract class View
{
    private BotContextScope? _operation;
    private ViewData? _viewData;
    private ViewDefaults _defaults = new ViewDefaults().Freeze();

    /// <summary>Gets the current operation's original context. Initialized by the library before DI returns the View.</summary>
    /// <exception cref="InvalidOperationException">The View was not resolved through the bot's scoped DI registration, or the operation ended.</exception>
    protected BotContext Context => (_operation ?? throw NotInitialized()).Required;

    /// <summary>Gets the same prepared-data container used by middleware, controllers and other Views of this update.</summary>
    /// <exception cref="InvalidOperationException">The View has not been initialized, or the operation ended.</exception>
    protected ViewData ViewData
    {
        get
        {
            _ = Context;
            return _viewData!;
        }
    }

    /// <summary>Gets the translations and formatters (dates, sizes, plurals) in the update's language.</summary>
    protected Localization.BotStrings Strings => Localization.BotStrings.For(Context);

    internal void Initialize(BotContextScope operation, ViewData viewData, ViewDefaults? defaults = null)
    {
        if (_operation is not null && !ReferenceEquals(_operation, operation))
            throw new InvalidOperationException($"View {GetType().Name} cannot be shared between bot operation scopes.");
        _operation = operation;
        _viewData = viewData;
        if (defaults is not null) _defaults = defaults;
    }

    private InvalidOperationException NotInitialized() => new(
        $"View {GetType().Name} has not been initialized. Resolve it from TelegramBotForge's scoped services during an update; do not construct contextual Views manually.");

    /// <summary>Starts an immutable message using the calling screen's annotations. Screen names must be unique.</summary>
    protected Message Message([CallerMemberName] string screen = "") =>
        new(GetType().FullName + "." + screen, ViewMetadata.For(GetType(), screen), ConfigurePagination, defaults: _defaults);

    /// <summary>
    /// Pagination defaults of this view, between the bot's defaults and the overrides of a single call.
    /// </summary>
    protected virtual void ConfigurePagination(PaginationOptions options)
    {
    }

}

/// <summary>
/// Defaults of all views of the bot. Set them with <c>ConfigureViews</c> at startup.
/// </summary>
/// <example>
/// <code>
/// builder.Services.AddTelegramBot(builder.Configuration)
///     .ConfigureViews(views =>
///     {
///         views.BackText = "⬅ Back";
///         views.Pagination(p => p.Previous("◀").Next("▶").AtEdges(PaginationEdge.Placeholder));
///     });
/// </code>
/// </example>
public sealed class ViewDefaults
{
    private readonly List<Action<PaginationOptions>> _pagination = [];
    private PaginationOptions? _paginationSnapshot;
    private bool _frozen;
    private string _backText = "« Back";
    private string _nextText = "Next »";
    private string _confirmText = "✅ Confirm";
    private string _cancelText = "✖ Cancel";

    /// <summary>Gets or sets the label of back buttons. "« Back" by default.</summary>
    public string BackText { get => _backText; set { EnsureMutable(); _backText = value; } }

    /// <summary>Gets or sets the label of next buttons. "Next »" by default.</summary>
    public string NextText { get => _nextText; set { EnsureMutable(); _nextText = value; } }

    /// <summary>Gets or sets the label of confirm buttons. "✅ Confirm" by default.</summary>
    public string ConfirmText { get => _confirmText; set { EnsureMutable(); _confirmText = value; } }

    /// <summary>Gets or sets the label of cancel buttons. "✖ Cancel" by default.</summary>
    public string CancelText { get => _cancelText; set { EnsureMutable(); _cancelText = value; } }

    /// <summary>
    /// Changes the pagination of every view. Can be called more than once; the changes are applied in order.
    /// </summary>
    public ViewDefaults Pagination(Action<PaginationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        EnsureMutable();
        _pagination.Add(configure);
        return this;
    }

    internal PaginationOptions CreatePaginationOptions()
    {
        if (_paginationSnapshot is not null) return _paginationSnapshot.Clone();
        var options = new PaginationOptions();
        foreach (var configure in _pagination)
            configure(options);
        return options;
    }

    internal ViewDefaults Freeze()
    {
        if (_frozen) return this;
        _paginationSnapshot = CreatePaginationOptions().Clone();
        _pagination.Clear();
        _frozen = true;
        return this;
    }

    private void EnsureMutable()
    {
        if (_frozen) throw new InvalidOperationException("View defaults are frozen for this bot. Configure them before starting or resolving bot services.");
    }
}
