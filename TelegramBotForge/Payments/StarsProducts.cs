using System.Globalization;

namespace TelegramBotForge.Payments;

/// <summary>
/// Something users can buy with Telegram Stars.
/// </summary>
/// <param name="Code">The id of the product in your code and in <c>[Paid("code")]</c>: 1–32 letters, digits, <c>_</c>, <c>-</c> or <c>.</c>.</param>
/// <param name="Title">The name on the invoice, 1–32 characters.</param>
/// <param name="Description">The description on the invoice, 1–255 characters.</param>
/// <param name="Price">The price in Stars, at least 1.</param>
public sealed record StarsProduct(string Code, string Title, string Description, int Price)
{
    internal const int MaxCodeLength = 32;

    /// <summary>
    /// Gets the version of what the product gives, such as "2" or "2026-12". An invoice remembers it,
    /// and a payment for an older revision is declined: change it when the term or limits change without a new price.
    /// </summary>
    public string? Revision { get; init; }

    /// <summary>
    /// Checks the product against Telegram's limits.
    /// </summary>
    /// <exception cref="ArgumentException">A value is outside Telegram's limits.</exception>
    public void Validate()
    {
        if (!IsValidCode(Code))
            throw new ArgumentException($"Stars product code \"{Code}\" is not valid: use 1 to {MaxCodeLength} letters, digits, '_', '-' or '.'.");
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 32)
            throw new ArgumentException($"Stars product \"{Code}\" needs a title of 1 to 32 characters.");
        if (string.IsNullOrWhiteSpace(Description) || Description.Length > 255)
            throw new ArgumentException($"Stars product \"{Code}\" needs a description of 1 to 255 characters.");
        if (Price < 1)
            throw new ArgumentException($"Stars product \"{Code}\" needs a price of at least 1 Star.");
        if (Revision is not null && (Revision.Length is 0 or > 24 || !Revision.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')))
            throw new ArgumentException($"Stars product \"{Code}\" has revision \"{Revision}\": use 1 to 24 letters, digits, '_', '-' or '.'.");
    }

    internal static bool IsValidCode(string? code) =>
        !string.IsNullOrEmpty(code) &&
        code.Length <= MaxCodeLength &&
        code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}

/// <summary>
/// Where the bot finds its products. The default is the list given to <c>AddStars</c>; register your own with
/// <c>UseStarsProducts&lt;T&gt;()</c>, for example to read products and prices from a database.
/// The no-argument registration is singleton; pass ServiceLifetime.Scoped for operation-scoped dependencies.
/// </summary>
public interface IStarsProducts
{
    /// <summary>
    /// Finds a product by its code, or returns <c>null</c>.
    /// </summary>
    ValueTask<StarsProduct?> FindAsync(string code, CancellationToken ct);
}

/// <summary>
/// The products given to <c>AddStars</c>, kept in memory.
/// </summary>
/// <example>
/// <code>
/// .AddStars(stars => stars
///     .Product("premium_month", "Premium", "30 days of Premium", price: 100)
///     .Product("boost", "Boost", "Your profile first for a day", price: 25))
/// </code>
/// </example>
public sealed class StarsCatalog : IStarsProducts
{
    private readonly Dictionary<string, StarsProduct> _products = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets all products.
    /// </summary>
    public IReadOnlyCollection<StarsProduct> Products => _products.Values;

    /// <summary>
    /// Adds a product.
    /// </summary>
    public StarsCatalog Product(string code, string title, string description, int price) =>
        Product(new StarsProduct(code, title, description, price));

    /// <summary>
    /// Adds a product.
    /// </summary>
    /// <exception cref="ArgumentException">The product is not valid, or its code is used twice.</exception>
    public StarsCatalog Product(StarsProduct product)
    {
        ArgumentNullException.ThrowIfNull(product);
        product.Validate();
        if (!_products.TryAdd(product.Code, product))
            throw new ArgumentException($"Stars product \"{product.Code}\" is added twice.", nameof(product));
        return this;
    }

    /// <inheritdoc/>
    public ValueTask<StarsProduct?> FindAsync(string code, CancellationToken ct) =>
        ValueTask.FromResult(_products.GetValueOrDefault(code));
}

/// <summary>
/// An order waiting for payment, checked by the library: valid invoice, the same buyer, the product still exists,
/// and the price has not changed. A <c>[PreCheckout]</c> action gets it as a parameter.
/// </summary>
/// <param name="Product">The product.</param>
/// <param name="UserId">The buyer.</param>
/// <param name="OrderId">The id of this order, created with the invoice.</param>
public sealed record StarsOrder(StarsProduct Product, long UserId, string OrderId)
{
    /// <summary>Gets the raw invoice payload Telegram sent with the order.</summary>
    public string InvoicePayload { get; init; } = "";

    /// <summary>Gets the currency of the order: "XTR" for Stars.</summary>
    public string Currency { get; init; } = StarsPayload.Currency;

    /// <summary>Gets the amount the user is about to pay, in Stars.</summary>
    public long TotalAmount { get; init; }
}

/// <summary>
/// An old invoice that the user tried to pay after the product's price or revision changed. A <c>[PriceChanged]</c> action gets it
/// as a parameter. The order is always declined; the action can tell the user and send a new invoice.
/// </summary>
/// <param name="Product">The product as it is now, with its new price and revision.</param>
/// <param name="UserId">The buyer.</param>
/// <param name="OldPrice">The price on the old invoice, in Stars.</param>
/// <param name="OldRevision">The revision on the old invoice, or <c>null</c> if it had none.</param>
public sealed record StarsPriceChange(StarsProduct Product, long UserId, long OldPrice, string? OldRevision)
{
    /// <summary>Gets the raw payload of the old invoice.</summary>
    public string InvoicePayload { get; init; } = "";

    /// <summary>Gets the current price, in Stars.</summary>
    public long NewPrice => Product.Price;

    /// <summary>Gets the current revision, or <c>null</c>.</summary>
    public string? NewRevision => Product.Revision;

    /// <summary>Gets whether the price changed; otherwise only the revision did.</summary>
    public bool PriceChanged => OldPrice != Product.Price;
}

/// <summary>
/// A completed payment. A <c>[Paid]</c> action gets it as a parameter. The Stars are already taken:
/// give the user what they bought, or refund with <see cref="ChargeId"/>.
/// </summary>
/// <param name="ProductCode">The code of the product.</param>
/// <param name="Product">The product, or <c>null</c> if it was removed after the invoice was sent.</param>
/// <param name="UserId">The buyer.</param>
/// <param name="Amount">The amount paid, in Stars.</param>
/// <param name="ChargeId">Telegram's id of the payment: needed for refunds and unique per payment.</param>
/// <param name="OrderId">The id of the order, created with the invoice.</param>
public sealed record StarsPayment(
    string ProductCode,
    StarsProduct? Product,
    long UserId,
    long Amount,
    string ChargeId,
    string OrderId)
{
    /// <summary>Gets the raw invoice payload Telegram sent with the payment.</summary>
    public string InvoicePayload { get; init; } = "";

    /// <summary>Gets the currency of the payment: "XTR" for Stars.</summary>
    public string Currency { get; init; } = StarsPayload.Currency;

    /// <summary>Gets the amount paid, in Stars; the same as <see cref="Amount"/>.</summary>
    public long TotalAmount => Amount;
}

/// <summary>
/// The invoice payload: <c>tbf:stars:{product}:{userId}:{orderId}</c>. It ties every payment to a product, a buyer and an order.
/// </summary>
internal readonly record struct StarsPayload(string ProductCode, long UserId, string OrderId)
{
    public const string Prefix = "tbf:stars:";
    public const string Currency = "XTR";

    public static StarsPayload New(string productCode, long userId, string? revision = null) =>
        new(productCode, userId, Guid.NewGuid().ToString("N")) { Revision = revision };

    public string? Revision { get; init; }

    public override string ToString() =>
        $"{Prefix}{ProductCode}:{UserId.ToString(CultureInfo.InvariantCulture)}:{OrderId}" + (Revision is null ? "" : ":" + Revision);

    public static bool IsStars(string? payload) =>
        payload is not null && payload.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool TryParse(string? payload, out StarsPayload result)
    {
        result = default;
        if (!IsStars(payload))
            return false;

        var parts = payload![Prefix.Length..].Split(':');
        if (parts.Length is not (3 or 4) ||
            parts.Length == 4 && parts[3].Length == 0 ||
            !StarsProduct.IsValidCode(parts[0]) ||
            !long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var userId) ||
            parts[2].Length != 32 ||
            !parts[2].All(char.IsAsciiHexDigitLower))
        {
            return false;
        }

        result = new StarsPayload(parts[0], userId, parts[2]) { Revision = parts.Length == 4 ? parts[3] : null };
        return true;
    }
}
