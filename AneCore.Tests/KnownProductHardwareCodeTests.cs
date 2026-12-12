using Coflnet.Ane.KnownProducts;

namespace AneCore.Tests;

public class KnownProductHardwareCodeTests
{
    private readonly KnownProductMatcher matcher = new(KnownProductSeed.LoadAll(includeExpandedCatalog: true));

    [TestCase("Xiaomi 23129RAA4G", "xiaomi-redmi-note-13-4g")]
    [TestCase("Xiaomi 2312DRAABG", "xiaomi-redmi-note-13-5g")]
    [TestCase("Xiaomi Redmi Note 13 256GB 23129RAA4G", "xiaomi-redmi-note-13-4g")]
    [TestCase("Xiaomi Redmi Note 13 256GB 2312DRAABG", "xiaomi-redmi-note-13-5g")]
    [TestCase("Redmi Note 13 256GB", "xiaomi-redmi-note-13")]
    [TestCase("Redmi Note 13 Pro 256GB", "xiaomi-redmi-note-13-pro")]
    [TestCase("OnePlus Nord 5G", "oneplus-nord")]
    [TestCase("OnePlus Nord 4", "oneplus-nord-4")]
    public void VerifiedHardwareCode_RefinesTheFamilyWithoutChangingUnrelatedAliases(string title, string id) =>
        Assert.That(matcher.Match(title)?.Id, Is.EqualTo(id));

    [TestCase("Redmi Note 13 4G 2312DRAABG", "xiaomi-redmi-note-13-4g")]
    [TestCase("Redmi Note 13 5G 23129RAA4G", "xiaomi-redmi-note-13-5g")]
    public void HardwareCode_DoesNotOverrideAnExplicitSiblingRadio(string title, string id) =>
        Assert.That(matcher.Match(title)?.Id, Is.EqualTo(id));
}
