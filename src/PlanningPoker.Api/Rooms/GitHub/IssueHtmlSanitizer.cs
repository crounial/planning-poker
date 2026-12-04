using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace PlanningPoker.Api.Rooms.GitHub;

/// <summary>The sanitized body and whether it was cut to fit the size cap.</summary>
internal sealed record SanitizedBody(string Html, bool Truncated);

/// <summary>
/// Makes GitHub's rendered issue body safe to store and show (plan section 6.2, the first of three layers; the browser
/// sanitizes again with Angular and the CSP is the backstop). An allowlist, not a blocklist: unknown tags, attributes,
/// styles, scripts and URL schemes are dropped. Nothing external ever loads: images become a link to the issue,
/// video becomes "Video attached: open on GitHub". Every link opens in a new tab with no referrer.
/// </summary>
internal static class IssueHtmlSanitizer
{
    public const int MaxBytes = 256 * 1024;

    private static readonly Uri _githubRoot = new("https://github.com/");

    private static readonly string[] _tags =
    [
        "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "code", "em", "strong",
        "del", "ins", "sub", "sup", "kbd", "a", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption", "details",
        "summary", "div", "span", "input", "b", "i", "s", "strike", "tt", "q", "samp", "var", "dl", "dt", "dd", "ruby",
        "rp", "rt",
    ];

    private static readonly string[] _attributes =
    [
        "href", "title", "alt", "width", "height", "align", "colspan", "rowspan", "open", "checked", "disabled", "type", "dir",
        "lang", "class",
    ];

    private static readonly string[] _classes =
    [
        "contains-task-list", "task-list-item", "task-list-item-checkbox", "markdown-alert", "markdown-alert-note",
        "markdown-alert-tip", "markdown-alert-important", "markdown-alert-warning", "markdown-alert-caution",
        "markdown-alert-title",
    ];

    public static SanitizedBody Sanitize(string? renderedHtml, string issueUrl)
    {
        if (string.IsNullOrWhiteSpace(renderedHtml))
        {
            return new SanitizedBody(string.Empty, false);
        }

        // 1. Replace what must never load or be wrapped, resolve links, so the allowlist sees only plain markup.
        var prepared = Prepare(renderedHtml, issueUrl);

        // 2. The allowlist. A new sanitizer per call keeps this instance free of shared mutable state.
        var sanitizer = CreateSanitizer();
        var clean = sanitizer.Sanitize(prepared);

        // 3. Force link and checkbox attributes, then cut at a block boundary if the body is too large.
        return Finish(clean);
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        // The library's defaults are generous (forms, buttons, inline styles): start from nothing.
        var options = new HtmlSanitizerOptions();
        options.AllowedTags.Clear();
        options.AllowedAttributes.Clear();
        options.AllowedCssProperties.Clear();
        options.AllowedAtRules.Clear();
        options.AllowedClasses.Clear();
        options.AllowedSchemes.Clear();
        options.AllowedTags.UnionWith(_tags);
        options.AllowedAttributes.UnionWith(_attributes);
        options.AllowedSchemes.UnionWith(["http", "https", "mailto"]);
        options.AllowedClasses.UnionWith(_classes);
        return new HtmlSanitizer(options)
        {
            KeepChildNodes = false,
            AllowDataAttributes = false,
        };
    }

    private static string Prepare(string html, string issueUrl)
    {
        var parser = new HtmlParser();
        var document = parser.ParseDocument(string.Empty);
        var root = document.CreateElement("div");
        foreach (var node in parser.ParseFragment(html, document.Body!).ToArray())
        {
            root.AppendChild(node);
        }

        foreach (var element in root.QuerySelectorAll("*").ToArray())
        {
            if (element.Parent is null)
            {
                continue;
            }

            var name = element.LocalName;
            if (name == "img")
            {
                ReplaceWithIssueLink(document, element, ImageLabel(element), issueUrl);
            }
            else if (name is "video" or "audio")
            {
                ReplaceWithIssueLink(document, element, name == "video" ? "Video attached: open on GitHub" : "Audio attached: open on GitHub", issueUrl);
            }
            else if (name is "picture" or "g-emoji" || name.Contains('-', StringComparison.Ordinal))
            {
                Unwrap(element);
            }
            else if (name == "a")
            {
                PrepareAnchor(element);
            }
        }

        return root.InnerHtml;
    }

    private static string ImageLabel(IElement image)
    {
        var alt = (image.GetAttribute("alt") ?? string.Empty).Trim();
        if (alt.Length > 80)
        {
            alt = alt[..80].TrimEnd() + "…";
        }

        return alt.Length == 0 ? "Image: open on GitHub" : $"Image ({alt}): open on GitHub";
    }

    private static void ReplaceWithIssueLink(IDocument document, IElement element, string label, string issueUrl)
    {
        var link = document.CreateElement("a");
        link.SetAttribute("href", issueUrl);
        link.TextContent = label;

        // GitHub wraps images in a link to the picture. Replace that whole link, so links never nest.
        var target = element.Closest("a") ?? element;
        target.Replace(link);
    }

    private static void PrepareAnchor(IElement anchor)
    {
        var href = (anchor.GetAttribute("href") ?? string.Empty).Trim();
        if (href.Length == 0 || href[0] == '#')
        {
            // Heading anchors ("#section") only work on github.com's own page.
            Unwrap(anchor);
            return;
        }

        if (Uri.TryCreate(_githubRoot, href, out var resolved)
            && resolved.Scheme is "http" or "https" or "mailto")
        {
            anchor.SetAttribute("href", resolved.AbsoluteUri);
        }
        else
        {
            anchor.RemoveAttribute("href");
        }
    }

    private static void Unwrap(IElement element)
    {
        var parent = element.Parent;
        if (parent is null)
        {
            return;
        }

        foreach (var child in element.ChildNodes.ToArray())
        {
            parent.InsertBefore(child, element);
        }

        element.Remove();
    }

    private static SanitizedBody Finish(string clean)
    {
        var parser = new HtmlParser();
        var document = parser.ParseDocument(string.Empty);
        var root = document.CreateElement("div");
        foreach (var node in parser.ParseFragment(clean, document.Body!).ToArray())
        {
            root.AppendChild(node);
        }

        foreach (var anchor in root.QuerySelectorAll("a").ToArray())
        {
            if (!anchor.HasAttribute("href"))
            {
                Unwrap(anchor);
                continue;
            }

            anchor.SetAttribute("target", "_blank");
            anchor.SetAttribute("rel", "noopener noreferrer nofollow");
        }

        // The description sits under the story's own title (an h2 on the board), so its headings start two levels
        // lower: GitHub's "# Heading" must not look like a new section of the page.
        foreach (var heading in root.QuerySelectorAll("h1,h2,h3,h4,h5,h6").ToArray())
        {
            var level = Math.Min(6, heading.LocalName[1] - '0' + 2);
            var demoted = root.Owner!.CreateElement("h" + (char)('0' + level));
            foreach (var child in heading.ChildNodes.ToArray())
            {
                demoted.AppendChild(child);
            }

            heading.Replace(demoted);
        }

        // Task-list checkboxes become plain text with a name: a disabled checkbox with no label fails the accessibility
        // audit, and the browser would have to carry form controls inside a description for nothing.
        foreach (var input in root.QuerySelectorAll("input").ToArray())
        {
            var done = input.HasAttribute("checked");
            var state = root.Owner!.CreateElement("span");
            state.SetAttribute("class", "task-state");
            state.SetAttribute("role", "img");
            state.SetAttribute("aria-label", done ? "Done" : "Not done");
            state.TextContent = done ? "\u2611" : "\u2610";
            input.Replace(state);
        }

        return Cap(root);
    }

    private static SanitizedBody Cap(IElement root)
    {
        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var node in root.ChildNodes)
        {
            var markup = node switch
            {
                IElement element => element.OuterHtml,
                IText text => text.Text.Length == 0 ? string.Empty : System.Net.WebUtility.HtmlEncode(text.Data),
                _ => string.Empty,
            };

            var size = Encoding.UTF8.GetByteCount(markup);
            if (bytes + size > MaxBytes)
            {
                return new SanitizedBody(builder.ToString().Trim(), true);
            }

            builder.Append(markup);
            bytes += size;
        }

        return new SanitizedBody(builder.ToString().Trim(), false);
    }
}
