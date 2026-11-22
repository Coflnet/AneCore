using Coflnet.Ane.ReferenceListings;
using HtmlAgilityPack;

namespace Coflnet.Ane.Tests;

public class CardmarketPageHtmlTests
{
    private static readonly Uri Product = new("https://www.cardmarket.com/en/Pokemon/Products/Singles/151/Charizard-ex-V3-MEW199");

    [TestCase("Price Trend")]
    [TestCase("Preis-Trend")]
    [TestCase("Tendance des prix")]
    [TestCase("Tendencia de precio")]
    [TestCase("Tendenza di prezzo")]
    public void ProductMetricRemainsUsableByExistingPreview(string label)
    {
        var clean = CardmarketPageHtml.Sanitize($"<h1>Charizard ex (MEW 199)<span class='text-muted'>151 - Singles</span></h1><dl class='labeled'><dt>From</dt><dd>10,00 €</dd><dt>{label}</dt><dd><span>377,84 €</span></dd></dl>");
        var result = new ReferenceListingPreviewService().Build(Product, clean, null);
        Assert.That(result.PriceCandidates.Single().Selector, Is.EqualTo("cardmarket:trend"));
        Assert.That(result.SelectedReference?.Price, Is.EqualTo(377.84));
        Assert.That(result.Listing.Title, Is.EqualTo("Charizard ex (MEW 199)"));
        Assert.That(result.SuggestedFilter.SearchTerm, Is.EqualTo("Charizard ex 199"));
        Assert.That(clean, Does.Not.Contain("From"));
    }

    [Test]
    public void ReconstructsOnlyPublicPriceAndCartStructure()
    {
        const string raw = """
            <script>private-script</script><style>.secret-style{}</style><header>private-account</header>
            <h1>Snorlax (LC 64)</h1><div class="article-row" id="articleRow2116752350" data-secret="private-data">
            <div class="seller-name"><a href="https://example.com/private-seller">private-seller</a></div>
            <div class="price-container new-price-layout" style="background:url(https://example.com/private-background)"><span>1,95 €</span></div>
            <div class="actions-container new-actions-layout"><form method="post" action="https://example.com/private-action" data-ajax-action="ShoppingCart_Add_Article">
            <input type="hidden" name="__cmtkn" value="private-token"><input type="number" name="amount[2116752350]" value="27">
            <button onclick="private-handler()" aria-label="Add to cart"><span class="fonticon-cart"></span>private-button-text</button>
            <a href="/en/Pokemon/Login?secret=private-url"><span class="fonticon-cart"></span></a>
            <span>private-comment</span></form></div></div>
            """;
        var clean = CardmarketPageHtml.Sanitize(raw);
        Assert.That(clean, Does.Not.Contain("private-"));
        Assert.That(clean, Does.Not.Contain("2116752350"));
        Assert.That(clean, Does.Not.Contain("https://"));
        Assert.That(clean, Does.Not.Contain("value="));
        Assert.That(clean, Does.Not.Contain("<form"));
        Assert.That(clean, Does.Not.Contain("<script"));
        Assert.That(clean, Does.Contain("new-price-layout"));
        Assert.That(clean, Does.Contain("new-actions-layout"));
        Assert.That(clean, Does.Contain("1,95"));
        Assert.That(clean, Does.Contain("name=\"__cmtkn\""));
        Assert.That(clean, Does.Contain("aria-label=\"Login required\""));
        Assert.That(clean, Does.Contain("aria-label=\"Add to cart\""));
    }

    [TestCase("377,84 € private-account")]
    [TestCase("377,84 € / 100,00 €")]
    [TestCase("https://example.com/377")]
    [TestCase("€377,84 USD")]
    public void RejectsStatisticsThatAreNotOneExactCurrencyAmount(string price)
    {
        var clean = CardmarketPageHtml.Sanitize($"<dl class='labeled'><dt>Price Trend</dt><dd>{price}</dd></dl>");
        Assert.That(new ReferenceListingPreviewService().Build(Product, clean, null).PriceCandidates, Is.Empty);
    }

    [Test]
    public void ConflictingMetricsCannotBecomeAnUnambiguousReference()
    {
        var clean = CardmarketPageHtml.Sanitize("<dl class='labeled'><dt>Price Trend</dt><dd>100,00 €</dd><dt>Preis-Trend</dt><dd>200,00 €</dd></dl>");
        Assert.That(new ReferenceListingPreviewService().Build(Product, clean, null).PriceCandidates, Is.Empty);
    }

    [Test]
    public void BrowserViewMatchesOnlyItsProductAndExplicitFinish()
    {
        var reverse = new Uri(Product.AbsoluteUri + "?isReverseHolo=Y");
        var html = CardmarketPageHtml.Sanitize("<dl class='labeled'><dt>Price Trend</dt><dd>100,00 €</dd></dl>");
        var snapshot = new CardmarketPageView(reverse.AbsoluteUri, html, DateTimeOffset.UtcNow);
        var service = new ReferenceListingPreviewService();
        Assert.That(snapshot.Preview(Product, service), Is.Null);
        Assert.That(snapshot.Preview(reverse, service)?.SelectedReference?.Price, Is.EqualTo(100));
        Assert.That((snapshot with { CapturedAt = DateTimeOffset.UtcNow.AddDays(-2) }).Preview(reverse, service), Is.Null);
    }

    [Test]
    public void CapturesChangedOfferLayoutWithoutUserText()
    {
        var clean = CardmarketPageHtml.Sanitize("<section id='table'><div class='brand-new-offer-layout'><form action='/account'><input value='private-field'>private-buyer</form></div></section>");
        Assert.That(clean, Does.Contain("brand-new-offer-layout").And.Not.Contain("private-").And.Not.Contain("/account"));
    }

    [Test]
    public void OutputIsBoundedAndClosedEvenForLargeDiagnosticRows()
    {
        var row = "<div class='article-row'><div class='actions-container'>" + string.Concat(Enumerable.Repeat("<div class='new-unknown-layout'><span class='fonticon-cart'></span></div>", 100)) + "</div></div>";
        var clean = CardmarketPageHtml.Sanitize(string.Concat(Enumerable.Repeat(row, 100)));
        Assert.That(clean.Length, Is.LessThanOrEqualTo(CardmarketPageHtml.MaxLength));
        Assert.That(clean, Does.EndWith("</body></html>"));
        var document = new HtmlDocument();
        document.LoadHtml(clean);
        Assert.That(document.DocumentNode.Descendants().SelectMany(n => n.Attributes).Select(a => a.Name).Distinct(),
            Is.SubsetOf(new[] { "charset", "id", "class", "name", "type", "role", "aria-label", "property", "content" }));
    }
}
