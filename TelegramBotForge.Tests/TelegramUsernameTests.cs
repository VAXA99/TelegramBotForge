using System.Globalization;

namespace TelegramBotForge.Tests;

public sealed class TelegramUsernameTests
{
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", null, null)]
    [InlineData("   ", null, null)]
    [InlineData("\t\r\n", null, null)]
    [InlineData("@", null, null)]
    [InlineData("@@@", null, null)]
    [InlineData(" @@@ ", null, null)]
    [InlineData("AuraUser", "AuraUser", "@AuraUser")]
    [InlineData("@AuraUser", "AuraUser", "@AuraUser")]
    [InlineData("@@AuraUser", "AuraUser", "@AuraUser")]
    [InlineData(" @@AuraUser ", "AuraUser", "@AuraUser")]
    [InlineData("\t@AuRa_UsEr42\r\n", "AuRa_UsEr42", "@AuRa_UsEr42")]
    [InlineData(" @Aura @User! ", "Aura @User!", "@Aura @User!")]
    [InlineData("@<Aura>&User", "<Aura>&User", "@<Aura>&User")]
    public void Normalization_preserves_content_and_greeting_adds_one_prefix(string? input, string? normalized, string? greeting)
    {
        Assert.Equal(normalized, TelegramUsername.NormalizeUsername(input));
        Assert.Equal(greeting, TelegramUsername.GetGreetingName(input));
        Assert.Equal(normalized, TelegramUsername.NormalizeUsername(normalized));
        Assert.Equal(greeting, TelegramUsername.GetGreetingName(greeting));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("tr-TR")]
    [InlineData("ru-RU")]
    public void Results_do_not_depend_on_current_culture(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            Assert.Equal("Iıİi_42@Name", TelegramUsername.NormalizeUsername(" @@Iıİi_42@Name "));
            Assert.Equal("@Iıİi_42@Name", TelegramUsername.GetGreetingName(" @@Iıİi_42@Name "));
            Assert.Null(TelegramUsername.NormalizeUsername(" @@@ "));
            Assert.Null(TelegramUsername.GetGreetingName(" @@@ "));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}
