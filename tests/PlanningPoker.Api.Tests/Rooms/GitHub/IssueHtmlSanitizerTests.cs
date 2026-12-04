using System.Text;
using AngleSharp.Html.Parser;
using PlanningPoker.Api.Rooms.GitHub;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

public sealed class IssueHtmlSanitizerTests
{
    private const string IssueUrl = "https://github.com/fake-org/app/issues/12";

    private static readonly string[] _allowedTags =
    [
        "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "code", "em", "strong",
        "del", "ins", "sub", "sup", "kbd", "a", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption", "details",
        "summary", "div", "span", "input", "b", "i", "s", "strike", "tt", "q", "samp", "var", "dl", "dt", "dd", "ruby",
        "rp", "rt",
    ];

    private static string Clean(string html) => IssueHtmlSanitizer.Sanitize(html, IssueUrl).Html;

    /// <summary>The invariants that hold for any body, however hostile.</summary>
    private static void AssertSafe(string output)
    {
        var document = new HtmlParser().ParseDocument("<body>" + output);
        foreach (var element in document.Body!.QuerySelectorAll("*"))
        {
            Assert.Contains(element.LocalName, _allowedTags);
            foreach (var attribute in element.Attributes)
            {
                Assert.False(attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase), $"event handler {attribute.Name}");
                Assert.DoesNotContain(attribute.Name, new[] { "src", "style", "srcset", "id", "formaction", "action", "xlink:href" });
            }

            if (element.LocalName == "a")
            {
                var href = element.GetAttribute("href")!;
                Assert.Matches("^(https?://|mailto:)", href);
                Assert.Equal("_blank", element.GetAttribute("target"));
                Assert.Equal("noopener noreferrer nofollow", element.GetAttribute("rel"));
                Assert.False(element.HasAttribute("referrerpolicy"));
            }

            // Form controls never survive: task-list checkboxes turn into text with a name.
            Assert.NotEqual("input", element.LocalName);
        }

        Assert.DoesNotContain("javascript:", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vbscript:", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", output, StringComparison.OrdinalIgnoreCase);
    }

    // The OWASP XSS filter-evasion samples that matter for markup that is already rendered, plus GitHub oddities.
    public static TheoryData<string> Hostile =>
    [
        "<script>alert(1)</script>",
        "<SCRIPT SRC=http://evil.example/xss.js></SCRIPT>",
        "<scr<script>ipt>alert(1)</scr</script>ipt>",
        "<IMG SRC=\"javascript:alert('XSS');\">",
        "<IMG SRC=javascript:alert('XSS')>",
        "<IMG SRC=JaVaScRiPt:alert('XSS')>",
        "<IMG SRC=`javascript:alert(\"RM'XSS\")`>",
        "<IMG \"\"\"><SCRIPT>alert(\"XSS\")</SCRIPT>\">",
        "<IMG SRC=x onerror=\"alert(1)\">",
        "<IMG SRC=\"x\" onerror=alert(1) onload=alert(2)>",
        "<IMG SRC=&#106;&#97;&#118;&#97;&#115;&#99;&#114;&#105;&#112;&#116;&#58;&#97;&#108;&#101;&#114;&#116;&#40;&#39;&#88;&#83;&#83;&#39;&#41;>",
        "<IMG SRC=\"jav&#x09;ascript:alert('XSS');\">",
        "<IMG SRC=\" &#14;  javascript:alert('XSS');\">",
        "<a href=\"javascript:alert(1)\">click</a>",
        "<a href=\"  JaVaScRiPt:alert(1)\">click</a>",
        "<a href=\"jav&#x09;ascript:alert(1)\">click</a>",
        "<a href=\"&#106;avascript:alert(1)\">click</a>",
        "<a href=\"vbscript:msgbox(1)\">click</a>",
        "<a href=\"data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==\">click</a>",
        "<a href=\"file:///etc/passwd\">click</a>",
        "<a href=\"ftp://example.com/x\">click</a>",
        "<a href=\"//evil.example/x\" onclick=\"alert(1)\">click</a>",
        "<a href=\"https://example.com\" onmouseover=\"alert(1)\" style=\"position:fixed\">click</a>",
        "<a href=\"https://example.com\" target=\"_self\" rel=\"opener\">click</a>",
        "<svg onload=alert(1)>",
        "<svg><script>alert(1)</script></svg>",
        "<svg><a xlink:href=\"javascript:alert(1)\"><text>x</text></a></svg>",
        "<math><mi xlink:href=\"javascript:alert(1)\">x</mi></math>",
        "<iframe src=\"https://evil.example\"></iframe>",
        "<iframe srcdoc=\"<script>alert(1)</script>\"></iframe>",
        "<object data=\"https://evil.example/x.swf\"></object>",
        "<embed src=\"https://evil.example/x.swf\">",
        "<video src=\"https://evil.example/x.mp4\" onerror=\"alert(1)\"></video>",
        "<video><source src=\"x.mp4\" onerror=\"alert(1)\"></video>",
        "<audio src=x onerror=alert(1)></audio>",
        "<form action=\"https://evil.example\"><input name=password><button formaction=\"https://evil.example\">go</button></form>",
        "<input type=\"text\" value=\"x\" onfocus=\"alert(1)\" autofocus>",
        "<button onclick=\"alert(1)\">x</button>",
        "<style>body{background:url(javascript:alert(1))}</style>",
        "<p style=\"background:url(javascript:alert(1))\">x</p>",
        "<p style=\"width:expression(alert(1))\">x</p>",
        "<link rel=\"stylesheet\" href=\"https://evil.example/x.css\">",
        "<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">",
        "<base href=\"https://evil.example/\">",
        "<body onload=alert(1)>",
        "<div id=\"x\" class=\"foo bar\" data-x=\"y\" onclick=\"alert(1)\">x</div>",
        "<details open ontoggle=alert(1)><summary>x</summary></details>",
        "<marquee onstart=alert(1)>x</marquee>",
        "<xss style=\"behavior:url(x.htc)\">x</xss>",
        "<custom-element onclick=alert(1)>x</custom-element>",
        "<g-emoji class=\"g-emoji\" alias=\"tada\" onclick=\"alert(1)\">🎉</g-emoji>",
        "<template><script>alert(1)</script></template>",
        "<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\"></noscript>",
        "<textarea></textarea><script>alert(1)</script>",
        "<![CDATA[<script>alert(1)</script>]]>",
        "<!--[if gte IE 4]><script>alert(1)</script><![endif]-->",
        "<img src=\"x\"><img src=\"y\" onerror=\"alert(1)\">",
        "<picture><source srcset=\"x.png\" onerror=\"alert(1)\"><img src=\"x.png\"></picture>",
        "<table background=\"javascript:alert(1)\"><tr><td background=\"javascript:alert(1)\">x</td></tr></table>",
        "<a href=\"#\" onclick=\"alert(1)\">x</a>",
        "<a href=\"\">empty</a>",
        "<a>no href</a>",
        "\u003Cscript\u003Ealert(1)\u003C/script\u003E",
        "<p>unterminated <a href=\"https://example.com\" <script>alert(1)</script>",
    ];

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_markup_comes_out_safe(string html)
    {
        AssertSafe(Clean(html));
    }

    [Fact]
    public void Ordinary_markdown_output_is_kept()
    {
        var html = """
            <h2>Goal</h2>
            <p>Make the <strong>login</strong> page <em>fast</em>. See <code>Foo.Bar()</code> and <a href="https://example.com/docs">the docs</a>.</p>
            <ul class="contains-task-list"><li class="task-list-item"><input type="checkbox" class="task-list-item-checkbox" disabled checked> done</li>
            <li class="task-list-item"><input type="checkbox" class="task-list-item-checkbox" disabled> todo</li></ul>
            <table><thead><tr><th>A</th><th align="right">B</th></tr></thead><tbody><tr><td>1</td><td colspan="1">2</td></tr></tbody></table>
            <pre><code>var x = 1 &lt; 2;</code></pre>
            <blockquote><p>quoted</p></blockquote>
            <details open><summary>More</summary><p>hidden</p></details>
            """;

        var output = Clean(html);

        AssertSafe(output);
        Assert.Contains("<h4>Goal</h4>", output, StringComparison.Ordinal);
        Assert.Contains("<strong>login</strong>", output, StringComparison.Ordinal);
        Assert.Contains("<code>Foo.Bar()</code>", output, StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/docs\"", output, StringComparison.Ordinal);
        Assert.Contains("class=\"contains-task-list\"", output, StringComparison.Ordinal);
        Assert.Contains("class=\"task-list-item\"", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<input", output, StringComparison.Ordinal);
        Assert.Contains("<span class=\"task-state\" role=\"img\" aria-label=\"Done\">\u2611</span>", output, StringComparison.Ordinal);
        Assert.Contains("<span class=\"task-state\" role=\"img\" aria-label=\"Not done\">\u2610</span>", output, StringComparison.Ordinal);
        Assert.Contains("<th align=\"right\">B</th>", output, StringComparison.Ordinal);
        Assert.Contains("var x = 1 &lt; 2;", output, StringComparison.Ordinal);
        Assert.Contains("<details open=\"\"><summary>More</summary>", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Headings_start_two_levels_below_the_story_title_and_stop_at_six()
    {
        var output = Clean("<h1>One</h1><h2>Two</h2><h3>Three</h3><h4>Four</h4><h5>Five</h5><h6>Six</h6><h2><em>Styled</em> two</h2>");

        Assert.Equal(
            "<h3>One</h3><h4>Two</h4><h5>Three</h5><h6>Four</h6><h6>Five</h6><h6>Six</h6><h4><em>Styled</em> two</h4>",
            output);
    }

    [Fact]
    public void Links_open_in_a_new_tab_without_a_referrer()
    {
        var output = Clean("<p><a href=\"https://example.com/x\" target=\"_self\" rel=\"opener\">x</a> <a href=\"mailto:a@example.com\">mail</a></p>");

        Assert.Equal(
            "<p><a href=\"https://example.com/x\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">x</a> "
            + "<a href=\"mailto:a@example.com\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">mail</a></p>",
            output);
    }

    [Fact]
    public void Relative_links_resolve_against_github_and_heading_anchors_disappear()
    {
        var output = Clean(
            "<div class=\"markdown-heading\"><h2 class=\"heading-element\">Title</h2>"
            + "<a id=\"user-content-title\" class=\"anchor\" aria-label=\"Permalink: Title\" href=\"#title\"><svg class=\"octicon\"><path d=\"M1\"/></svg></a></div>"
            + "<p>See <a href=\"/fake-org/app/issues/3\">#3</a> and <a href=\"../../pull/4\">#4</a>.</p>");

        AssertSafe(output);
        Assert.Contains("<h4>Title</h4>", output, StringComparison.Ordinal);
        Assert.DoesNotContain("octicon", output, StringComparison.Ordinal);
        Assert.DoesNotContain("#title", output, StringComparison.Ordinal);
        Assert.Contains("href=\"https://github.com/fake-org/app/issues/3\"", output, StringComparison.Ordinal);
        Assert.Contains("href=\"https://github.com/pull/4\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public void An_image_becomes_a_link_to_the_issue_and_nothing_loads()
    {
        var output = Clean(
            "<p><img src=\"https://private-user-images.githubusercontent.com/1/2.png?jwt=SECRET\" alt=\"Login screen\"></p>"
            + "<p><a href=\"https://github.com/user-attachments/assets/abc\"><img src=\"https://camo.githubusercontent.com/x\" alt=\"\"></a></p>");

        AssertSafe(output);
        Assert.DoesNotContain("SECRET", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", output, StringComparison.Ordinal);
        Assert.DoesNotContain("camo", output, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"{IssueUrl}\"", output, StringComparison.Ordinal);
        Assert.Contains("Image (Login screen): open on GitHub", output, StringComparison.Ordinal);
        Assert.Contains("Image: open on GitHub", output, StringComparison.Ordinal);

        // The linked image is one link, not a link inside a link.
        Assert.DoesNotContain("<a href=\"https://github.com/user-attachments", output, StringComparison.Ordinal);
        Assert.Equal(2, output.Split("<a ", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void A_video_becomes_a_link_to_the_issue()
    {
        var output = Clean("<p><video src=\"https://github.com/user-attachments/assets/v\" controls></video></p>");

        AssertSafe(output);
        Assert.Contains("Video attached: open on GitHub", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<video", output, StringComparison.Ordinal);
        Assert.DoesNotContain("user-attachments", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Emoji_and_other_custom_elements_keep_their_text()
    {
        var output = Clean("<p>Ship it <g-emoji class=\"g-emoji\" alias=\"tada\">🎉</g-emoji></p>");

        Assert.Equal("<p>Ship it 🎉</p>", output);
    }

    [Fact]
    public void Unknown_classes_are_dropped()
    {
        var output = Clean("<div class=\"highlight highlight-source-js notranslate\"><pre>x</pre></div><p class=\"markdown-alert-title\">Note</p>");

        Assert.DoesNotContain("highlight", output, StringComparison.Ordinal);
        Assert.Contains("markdown-alert-title", output, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_body_is_stored_as_nothing()
    {
        Assert.Equal(new SanitizedBody(string.Empty, false), IssueHtmlSanitizer.Sanitize(null, IssueUrl));
        Assert.Equal(new SanitizedBody(string.Empty, false), IssueHtmlSanitizer.Sanitize("  \n ", IssueUrl));
    }

    [Fact]
    public void A_huge_body_is_cut_at_a_block_boundary_and_stays_well_formed()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < 20_000; i++)
        {
            builder.Append("<p>Paragraph number ").Append(i).Append(" with <strong>some</strong> text in it.</p>\n");
        }

        var body = IssueHtmlSanitizer.Sanitize(builder.ToString(), IssueUrl);

        Assert.True(body.Truncated);
        Assert.InRange(Encoding.UTF8.GetByteCount(body.Html), 200_000, IssueHtmlSanitizer.MaxBytes);
        Assert.EndsWith("</p>", body.Html, StringComparison.Ordinal);
        var document = new HtmlParser().ParseDocument("<body>" + body.Html);
        var paragraphs = document.Body!.QuerySelectorAll("body > p").Length;
        Assert.Equal(paragraphs, body.Html.Split("<p>", StringSplitOptions.None).Length - 1);
        Assert.Equal(paragraphs, body.Html.Split("</p>", StringSplitOptions.None).Length - 1);
        Assert.Contains($"Paragraph number {paragraphs - 1} ", body.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_body_under_the_cap_is_not_marked_cut()
    {
        Assert.False(IssueHtmlSanitizer.Sanitize("<p>small</p>", IssueUrl).Truncated);
    }
}
