using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Atya.Admin.Email;

/// <summary>Checks a customised template: required parts and limits, placeholders, and blocked HTML. It rejects; it never rewrites.</summary>
internal static class EmailTemplateValidator
{
    internal const int MaxSubject = 200;
    internal const int MaxHtml = 100_000;
    internal const int MaxText = 20_000;

    private static readonly HashSet<string> BlockedTags = new(["script", "iframe", "object", "embed", "form", "input", "button", "base"], StringComparer.Ordinal);

    private static readonly HashSet<string> UrlAttributes = new(["href", "src", "xlink:href", "action", "formaction"], StringComparer.Ordinal);

    /// <summary>Validates a draft against its declared template.</summary>
    /// <param name="declared">The declared template (it decides which placeholders exist).</param>
    /// <param name="subject">The draft subject.</param>
    /// <param name="html">The draft HTML.</param>
    /// <param name="text">The draft plain text.</param>
    /// <returns>Field errors by camelCase field name; empty when valid.</returns>
    public static Dictionary<string, string[]> Validate(EmailTemplateDefinition declared, string? subject, string? html, string? text)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out List<string>? list))
            {
                errors[field] = list = [];
            }

            list.Add(message);
        }

        if (string.IsNullOrWhiteSpace(subject))
        {
            Add("subject", "Enter a subject.");
        }
        else if (subject.Contains('\r', StringComparison.Ordinal) || subject.Contains('\n', StringComparison.Ordinal))
        {
            Add("subject", "The subject must be a single line.");
        }
        else if (subject.Length > MaxSubject)
        {
            Add("subject", $"The subject must be at most {MaxSubject} characters.");
        }

        if (string.IsNullOrWhiteSpace(html))
        {
            Add("html", "Enter the HTML.");
        }
        else if (html.Length > MaxHtml)
        {
            Add("html", $"The HTML must be at most {MaxHtml:N0} characters.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            Add("text", "Enter the plain text.");
        }
        else if (text.Length > MaxText)
        {
            Add("text", $"The plain text must be at most {MaxText:N0} characters.");
        }

        var allowed = new HashSet<string>(declared.Placeholders, StringComparer.Ordinal);
        allowed.UnionWith(EmailPlaceholders.Automatic);
        foreach ((string field, string? value) in new[] { ("subject", subject), ("html", html), ("text", text) })
        {
            foreach (string name in EmailPlaceholders.Find(value).Where(name => !allowed.Contains(name)))
            {
                Add(field, $"The placeholder {{{{{name}}}}} is not available in this template.");
            }
        }

        var used = new HashSet<string>(EmailPlaceholders.Find(html), StringComparer.Ordinal);
        used.UnionWith(EmailPlaceholders.Find(text));
        foreach (string name in declared.Placeholders.Where(name => !used.Contains(name)))
        {
            Add("html", $"The template must still use {{{{{name}}}}}.");
        }

        if (!string.IsNullOrWhiteSpace(html) && html.Length <= MaxHtml)
        {
            IReadOnlyList<string> blocked = FindBlocked(html);
            if (blocked.Count > 0)
            {
                Add("html", $"This HTML contains content that is not allowed: {string.Join(", ", blocked)}.");
            }
        }

        return errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>Lists the blocked items an HTML document contains, each once, in a fixed order.</summary>
    /// <param name="html">The HTML.</param>
    /// <returns>Names such as <c>&lt;script&gt;</c>, <c>on* attributes</c> or <c>javascript: URLs</c>.</returns>
    internal static IReadOnlyList<string> FindBlocked(string html)
    {
        IHtmlDocument document = new HtmlParser().ParseDocument(html);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<INode>();
        pending.Push(document);

        while (pending.Count > 0)
        {
            INode node = pending.Pop();
            foreach (INode child in node.ChildNodes)
            {
                pending.Push(child);
            }

            if (node is IHtmlTemplateElement template)
            {
                pending.Push(template.Content);
            }

            if (node is not IElement element)
            {
                continue;
            }

            string tag = element.LocalName.ToLowerInvariant();
            if (BlockedTags.Contains(tag))
            {
                found.Add($"<{tag}>");
            }

            if (tag == "meta" && element.HasAttribute("http-equiv"))
            {
                found.Add("<meta http-equiv>");
            }

            foreach (IAttr attribute in element.Attributes)
            {
                string name = attribute.Name.ToLowerInvariant();
                if (name.StartsWith("on", StringComparison.Ordinal))
                {
                    found.Add("on* attributes");
                }
                else if (UrlAttributes.Contains(name) && BlockedUrl(name, attribute.Value) is { } item)
                {
                    found.Add(item);
                }
            }
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    private static string? BlockedUrl(string attribute, string value)
    {
        // Browsers ignore whitespace and control characters inside the scheme ("java\tscript:").
        string url = new([.. value.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c))]);
        url = url.ToLowerInvariant();
        if (url.StartsWith("javascript:", StringComparison.Ordinal))
        {
            return "javascript: URLs";
        }

        if (url.StartsWith("vbscript:", StringComparison.Ordinal))
        {
            return "vbscript: URLs";
        }

        if (url.StartsWith("data:", StringComparison.Ordinal) && !(attribute == "src" && url.StartsWith("data:image/", StringComparison.Ordinal)))
        {
            return "data: URLs";
        }

        return null;
    }
}
