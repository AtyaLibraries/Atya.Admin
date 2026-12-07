using System.Net;

namespace Atya.Admin.Email;

/// <summary>A rendered message.</summary>
/// <param name="Subject">The subject (one line).</param>
/// <param name="Html">The HTML body; every value is HTML-encoded.</param>
/// <param name="Text">The plain-text body; values as they are.</param>
internal sealed record RenderedEmail(string Subject, string Html, string Text);

/// <summary>Renders templates: <c>{{name}}</c> is replaced in one pass; values are HTML-encoded in the HTML body only.</summary>
internal static class EmailRenderer
{
    /// <summary>Checks that every declared placeholder has a value. Names the missing ones, never values.</summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The values of the email.</param>
    /// <returns>The names of the declared placeholders without a value.</returns>
    public static IReadOnlyList<string> Missing(EmailTemplateDefinition template, IReadOnlyDictionary<string, string> values) =>
        template.Placeholders.Where(name => !values.ContainsKey(name)).ToList();

    public static RenderedEmail Render(
        EmailTemplateDefinition template,
        IReadOnlyDictionary<string, string> values,
        string productName,
        string recipientName)
    {
        string Lookup(string name) =>
            name switch
            {
                EmailPlaceholders.ProductName => productName,
                EmailPlaceholders.RecipientName => recipientName,
                _ => values.TryGetValue(name, out string? value)
                    ? value
                    : throw new InvalidOperationException($"The email template '{template.Key}' has no value for '{name}'."),
            };

        string subject = EmailPlaceholders.Render(template.Subject, Lookup);
        string html = EmailPlaceholders.Render(template.Html, name => WebUtility.HtmlEncode(Lookup(name)));
        string text = EmailPlaceholders.Render(template.Text, Lookup);

        // A header must stay on one line, whatever a value contains.
        subject = subject.ReplaceLineEndings(" ").Trim();
        return new RenderedEmail(subject, html, text);
    }
}
