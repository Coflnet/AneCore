using Coflnet.Ane.KnownProducts;

namespace AneCore.Tests;

[TestFixture]
public class KnownProductApparelStyleTests
{
    private static readonly KnownProductMatcher Matcher = new(KnownProductSeed.LoadAll(includeExpandedCatalog: true));

    [TestCase("Patagonia Better Sweater STY25528FA24 Gr. M", null, "patagonia-25528")]
    [TestCase("Patagonia better sweater Style #25618", null, "patagonia-25618")]
    [TestCase("ITEM 84218 SP26", "Patagonia", "patagonia-84218")]
    [TestCase("Patagonia Men's Nano Puff jacket 84212", null, "patagonia-84212")]
    [TestCase("Patagonia Men's Nano Puff jacket 84213", null, "patagonia-84213")]
    [TestCase("Carhartt Detroit Duck Jacket 103828", null, "carhartt-103828")]
    [TestCase("Carhartt Rugged Flex 106234", null, "carhartt-106234")]
    [TestCase("Fjällräven Vidda Pro F87177", null, "fjallraven-f87177")]
    [TestCase("Fjallraven Vidda Pro Ventilated f87178", null, "fjallraven-f87178")]
    [TestCase("F86702", "Fjällräven", "fjallraven-f86702")]
    public void MatchesManufacturerStyleWithBrandEvidence(string title, string? brand, string expected) =>
        Assert.That(Matcher.Match(title, brand)?.Id, Is.EqualTo(expected));

    [TestCase("25528", null)]
    [TestCase("STY25528FA24", null)]
    [TestCase("Patagonia Nano Puff Jacket", null)]
    [TestCase("Patagonia 84212x", null)]
    [TestCase("Patagonia 84212-3", null)]
    [TestCase("Patagonia package 0000000842123", null)]
    [TestCase("Patagonia STY84212XYZ", null)]
    [TestCase("Patagonia 84212 and 84213", null)]
    [TestCase("Patagonia STY25528FA24", "Carhartt")]
    [TestCase("Carhartt style #25528", "Patagonia")]
    [TestCase("Carhartt STY103828FA24", null)]
    [TestCase("F87177", null)]
    [TestCase("Fjällräven Vidda Pro 87177", null)]
    [TestCase("Fjällräven Vidda Pro F87177-3", null)]
    [TestCase("Fjällräven F87177 and F87178", null)]
    [TestCase("Carhartt F87177", "Fjällräven")]
    public void RejectsUnqualifiedNumbersConflictingStylesAndUnknownSuffixes(string title, string? brand) =>
        Assert.That(Matcher.Match(title, brand), Is.Null);

    [Test]
    public void VerifiedStyleAddsSearchAttributesAndPreservesListingColourSizeAndTextile()
    {
        var product = Matcher.Match("Patagonia STY25528FA24")!;
        var attributes = new Dictionary<string, string>
        {
            ["color"] = "navy", ["size"] = "XL", ["material"] = "fleece", ["fashion_type"] = "jacket",
        };
        var dropped = KnownProductAttributeConstraint.Apply(product, attributes);
        KnownProductImpliedAttributes.Fill(product, attributes, dropped);

        Assert.That(attributes, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["color"] = "navy", ["size"] = "XL", ["material"] = "fleece", ["article_number"] = "25528",
            ["garment_type"] = "jacket", ["gender"] = "men", ["fit"] = "regular", ["fabric_structure"] = "sweater knit fleece",
            ["closure"] = "full zip", ["fashion_type"] = "jacket",
        }));
    }

    [TestCase("F87177", "g-1000")]
    [TestCase("F87178", "g-1000 with stretch panels")]
    public void ViddaStylesHaveDistinctFabricSpecifications(string article, string fabric)
    {
        var product = Matcher.Match($"Fjällräven Vidda Pro {article}")!;
        Assert.That(KnownProductMatcher.IsExactApparelArticle(product), Is.True);
        Assert.That(KnownProductImpliedAttributes.ImpliedValue(product, "fabric_structure"), Is.EqualTo(fabric));
        Assert.That(product.PossibleAttributes.ContainsKey("gtin"), Is.False);
    }
}
