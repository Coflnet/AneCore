using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Coflnet.Ane.ReferenceListings;

/// <summary>Reconstructs a diagnostic product snapshot; never retains live page controls or account fields.</summary>
public static class CardmarketPageHtml
{
    public const int MaxLength = 32768;
    private static readonly Dictionary<string, string> Metrics = new[]
    {
        new[] { "Price Trend", "Preis-Trend", "Tendance des prix", "Tendencia de precio", "Tendenza di prezzo" },
        ["30-days average price", "30-Tages-Durchschnitt", "Prix moyen 30 jours", "Precio medio 30 dias", "Prezzo medio 30 giorni"],
        ["7-days average price", "7-Tages-Durchschnitt", "Prix moyen 7 jours", "Precio medio 7 dias", "Prezzo medio 7 giorni"],
        ["1-day average price", "1-Tages-Durchschnitt", "Prix moyen 1 jour", "Precio medio 1 dia", "Prezzo medio 1 giorno"]
    }.SelectMany(group => group.Select(label => (Label: label, Key: group[0])))
        .ToDictionary(pair => pair.Label, pair => pair.Key, StringComparer.OrdinalIgnoreCase);

    public static string Sanitize(string html)
    {
        var source = new HtmlDocument();
        source.LoadHtml((html ?? "")[..Math.Min(html?.Length ?? 0, MaxLength * 16)]);
        foreach (var noise in source.DocumentNode.Descendants().Where(n => n.Name is "script" or "style" or "iframe" or "noscript" or "template").ToArray()) noise.Remove();
        var output = new StringBuilder("<html><head><meta charset=\"utf-8\">");
        var heading = source.DocumentNode.Descendants("h1").FirstOrDefault();
        var title = Clean(string.Concat(heading?.ChildNodes.TakeWhile(n => !n.HasClass("text-muted")).Select(n => n.InnerText) ?? []));
        if (title.Length > 240 || title.Contains('@') || title.Contains("://") || title.Any(char.IsControl)) title = "";
        if (title.Length > 0) output.Append("<meta property=\"og:title\" content=\"").Append(Encode(title + " | Cardmarket")).Append("\">");
        output.Append("</head><body>");
        if (title.Length > 0) output.Append("<h1>").Append(Encode(title)).Append("</h1>");
        output.Append("<dl class=\"labeled\">");
        var metrics = new List<(string Label, string Price)>();
        foreach (var list in source.DocumentNode.Descendants("dl").Where(n => n.HasClass("labeled")))
        foreach (var dt in list.ChildNodes.Where(n => n.Name == "dt"))
        {
            var label = Clean(dt.InnerText);
            var dd = dt.NextSibling;
            while (dd != null && dd.NodeType != HtmlNodeType.Element) dd = dd.NextSibling;
            var price = dd?.Name == "dd" ? Clean(dd.InnerText) : "";
            if (Metrics.ContainsKey(label) && IsPrice(price)) metrics.Add((label, price));
        }
        foreach (var group in metrics.Distinct().GroupBy(pair => Metrics[pair.Label]).Where(group => group.Count() == 1))
        {
            var pair = group.Single();
            output.Append("<dt>").Append(Encode(pair.Label)).Append("</dt><dd>").Append(Encode(pair.Price)).Append("</dd>");
        }
        output.Append("</dl><section id=\"table\"><div class=\"article-table\"><div class=\"table-body\">");
        var rows = source.DocumentNode.Descendants().Where(n => n.HasClass("article-row")).Take(20).ToArray();
        if (rows.Length == 0 && source.DocumentNode.SelectSingleNode("//section[@id='table']") is { } table)
        {
            var remaining = 40;
            AppendStructure(output, table, 0, ref remaining);
        }
        foreach (var row in rows)
        {
            var fragment = new StringBuilder("<div class=\"article-row\">");
            // Seller/account columns are excluded. Unknown topology/classes remain only inside these public offer containers.
            var containers = row.Descendants().Where(n => n.HasClass("price-container") || n.HasClass("actions-container")
                || n.HasClass("amount-container") || n.HasClass("product-attributes")
                || Classes(n).Any(c => c.Contains("price", StringComparison.OrdinalIgnoreCase) || c.Contains("action", StringComparison.OrdinalIgnoreCase)))
                .ToHashSet();
            foreach (var container in containers.Where(n => !n.Ancestors().Any(containers.Contains)).Take(8))
            {
                var remaining = 60;
                AppendStructure(fragment, container, 0, ref remaining);
            }
            fragment.Append("</div>");
            if (output.Length + fragment.Length + 64 > MaxLength) break;
            output.Append(fragment);
        }
        output.Append("</div></div></section></body></html>");
        return output.ToString();
    }

    private static void AppendStructure(StringBuilder output, HtmlNode node, int depth, ref int remaining)
    {
        if (depth > 8 || remaining-- <= 0 || node.NodeType != HtmlNodeType.Element) return;
        var tag = node.Name switch { "button" => "button", "input" => "input", "select" => "select", "option" => "option", "span" => "span", _ => "div" };
        output.Append('<').Append(tag);
        var classes = Classes(node);
        if (classes.Length > 0) output.Append(" class=\"").Append(string.Join(' ', classes)).Append('"');
        if (node.Name == "form") output.Append(" name=\"cart-form\"");
        if (tag == "button") output.Append(" type=\"button\"");
        if (node.GetAttributeValue("role", "") == "button") output.Append(" role=\"button\"");
        if (tag == "input")
        {
            var type = node.GetAttributeValue("type", "text");
            if (type is "hidden" or "number" or "text" or "submit") output.Append(" type=\"").Append(type == "submit" ? "button" : type).Append('"');
        }
        if (tag is "input" or "select")
        {
            var name = node.GetAttributeValue("name", "");
            var field = Regex.Match(name, @"^(amount|idArticle|__cmtkn)(?:\[\d{1,20}\])?$");
            if (field.Success) output.Append(" name=\"").Append(field.Groups[1].Value).Append('"');
        }
        var action = node.GetAttributeValue("data-ajax-action", "");
        var label = Clean(node.GetAttributeValue("aria-label", node.GetAttributeValue("title", "")));
        if (Regex.IsMatch(action, @"^ShoppingCart_Add_[A-Za-z]{1,50}$") || Regex.IsMatch(label, @"^Add(?: one| 1)? to (?:your |the )?(?:shopping )?cart[.!]?$", RegexOptions.IgnoreCase))
            output.Append(" aria-label=\"Add to cart\"");
        else if (label is "Added to cart" or "Im Warenkorb") output.Append(" aria-label=\"Added to cart\"");
        else if (node.GetAttributeValue("href", "").Contains("/Login", StringComparison.Ordinal)) output.Append(" aria-label=\"Login required\"");
        output.Append('>');
        if (tag == "input") return;
        var text = Clean(node.InnerText);
        if (IsPrice(text)) output.Append(Encode(text));
        else if (node.HasClass("item-count") && Regex.IsMatch(text, @"^\d{1,6}$")) output.Append(text);
        else foreach (var child in node.ChildNodes) AppendStructure(output, child, depth + 1, ref remaining);
        output.Append("</").Append(tag).Append('>');
    }

    private static string[] Classes(HtmlNode node) => node.GetClasses().Where(c => Regex.IsMatch(c, @"^[A-Za-z][A-Za-z0-9_-]{0,39}$")).Take(8).ToArray();
    private static string Clean(string text) => Regex.Replace(HtmlEntity.DeEntitize(text), @"\s+", " ").Trim();
    private static string Encode(string text) => WebUtility.HtmlEncode(text);
    private static bool IsPrice(string text)
    {
        if (text.Length is 0 or > 48) return false;
        var match = ReferencePriceText.PriceRegex.Match(text);
        return match.Success && match.Index == 0 && match.Length == text.Length
            && match.Groups["currency"].Success != match.Groups["currency2"].Success;
    }
}
