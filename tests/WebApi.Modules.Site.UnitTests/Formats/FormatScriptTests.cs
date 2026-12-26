using System.Text.Json;
using Jint;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Formats;

/// <summary>
/// What the reader-side chooser stores, fetches, asks and sends. The script as served runs in Jint against a fake page
/// with just the browser objects it uses; it is not a browser (no layout, no real DOM).
/// </summary>
public sealed class FormatScriptTests
{
    private const string Beacon = "https://readers.example/v1/formats/beacon";
    private const string CountsQuestion = "May we also send anonymous layout counts";

    /// <summary>One page view: its own script engine over the browser's storage, which the next view gets.</summary>
    private sealed class View
    {
        private readonly Engine _engine = new();

        public View(string mode, string? stored = null, string culture = "en", string[]? allowed = null, bool beacon = true,
            int width = 1200, int words = 300, string? page = null)
        {
            var config = new FormatScript.Config(mode, 0, allowed ?? ["full"], mode == "measure" && beacon ? Beacon : null,
                "p1", culture, new PostFeatures("post.news", words, 0, 0, 0, 0));
            _engine.SetValue("CONFIG", JsonSerializer.Serialize(config, JsonSerializerOptions.Web));
            _engine.SetValue("STORED", stored);
            _engine.SetValue("WIDTH", width);
            _engine.Execute(FakePage);
            if (page is not null) _engine.Execute(page);
            _engine.Execute(FormatScript.Text);
            _engine.Advanced.ProcessTasks(); // the fake fetch's promises
        }

        private string Eval(string js) => _engine.Evaluate(js).ToString();

        public string? Stored => _engine.Evaluate("store['site-formats']") is var v && v.IsString() ? v.AsString() : null;

        /// <summary>The consent bar's question; null when no bar shows.</summary>
        public string? Question => _engine.Evaluate("question()") is var v && v.IsString() ? v.AsString() : null;

        public string Fetched => Eval("fetched.join(' ')");

        public string Sent => Eval("sent.join(' ')");

        /// <summary>What the body holds now, in order (the classes or ids of its nodes, nested ones in brackets).</summary>
        public string Body => Eval("outline(document.body)");

        public string Sheets => Eval("document.head.children.map(function (n) { return n.href; }).join(' ')");

        public View Click(string label)
        {
            _engine.Invoke("click", label);
            _engine.Advanced.ProcessTasks();
            return this;
        }

        /// <summary>The reader reads to the end and leaves.</summary>
        public View Leave()
        {
            _engine.Execute("window.scrollY = 5000; fire('scroll'); fire('pagehide')");
            return this;
        }
    }

    [Theory]
    [InlineData("contextual")]
    [InlineData("personalized")]
    [InlineData("measure")]
    public void A_reader_who_has_not_answered_is_not_stored_or_counted(string mode)
    {
        var view = new View(mode).Leave();

        view.Stored.ShouldBeNull();
        view.Sent.ShouldBeEmpty();
        (view.Question is null).ShouldBe(mode == "contextual");
    }

    [Fact]
    public void Contextual_chooses_by_device_and_post_and_stores_nothing()
    {
        var view = new View("contextual", allowed: ["full", "full-skim"], width: 400, words: 900).Leave();

        view.Fetched.ShouldBe("/news/a?format=full-skim");
        view.Stored.ShouldBeNull();
        view.Sent.ShouldBeEmpty();
        new View("contextual", allowed: ["full", "full-skim"], width: 1200, words: 900).Fetched.ShouldBeEmpty();
    }

    [Fact]
    public void A_stored_profile_changes_the_choice_only_where_the_site_personalizes()
    {
        const string likesSkim = """{"c":"y","p":{"full":{"v":5,"c":0},"full-skim":{"v":5,"c":5}},"n":10,"dp":3}""";

        new View("personalized", likesSkim, allowed: ["full", "full-skim"]).Fetched.ShouldBe("/news/a?format=full-skim");
        new View("contextual", likesSkim, allowed: ["full", "full-skim"]).Fetched.ShouldBeEmpty();
    }

    [Fact]
    public void Yes_to_a_question_naming_the_counts_sends_one_beacon_a_view()
    {
        var first = new View("measure");
        first.Question!.ShouldContain("anonymous counts");

        first.Click("Yes").Leave();

        first.Sent.ShouldBe(Beacon + """ {"publicId":"p1","format":"full","device":"desktop","depthBucket":4,"completed":true}""");
        var next = new View("measure", first.Stored);
        next.Question.ShouldBeNull();
        next.Leave().Sent.ShouldNotBeEmpty();
    }

    [Fact]
    public void No_stores_the_answer_and_sends_nothing()
    {
        var view = new View("measure").Click("No thanks").Leave();

        view.Stored.ShouldBe("""{"c":"n"}""");
        view.Sent.ShouldBeEmpty();
        var next = new View("measure", view.Stored);
        next.Question.ShouldBeNull();
        next.Leave().Sent.ShouldBeEmpty();
    }

    [Fact]
    public void A_yes_given_before_the_site_measured_is_asked_about_the_counts_and_sends_nothing_until_answered()
    {
        var before = new View("personalized").Click("Yes").Leave();
        before.Sent.ShouldBeEmpty();

        var view = new View("measure", before.Stored);

        view.Question!.ShouldStartWith(CountsQuestion);
        view.Leave().Sent.ShouldBeEmpty();
        view.Stored!.ShouldContain("\"c\":\"y\""); // the local profile goes on
        new View("measure", view.Stored).Question!.ShouldStartWith(CountsQuestion);
    }

    [Theory]
    [InlineData("Yes", true)]
    [InlineData("No thanks", false)]
    public void The_answer_about_the_counts_keeps_the_local_profile(string answer, bool counted)
    {
        var view = new View("measure", """{"c":"y","p":{"full":{"v":2,"c":1}},"n":2,"dp":1}""").Click(answer).Leave();

        view.Question.ShouldBeNull();
        view.Stored!.ShouldContain("\"c\":\"y\"");
        view.Stored!.ShouldContain("\"full\":{\"v\":3,\"c\":2}");
        (view.Sent.Length > 0).ShouldBe(counted);
        var next = new View("measure", view.Stored);
        next.Question.ShouldBeNull();
        (next.Leave().Sent.Length > 0).ShouldBe(counted);
    }

    /// <summary>A designed page: the post is replaced where it is, and what the page has around it is not touched.</summary>
    [Fact]
    public void A_swap_in_a_designed_page_keeps_the_trail_the_ads_and_the_related_posts()
    {
        const string page = """
            document.head.appendChild(sheet('mudtail.css')); document.head.appendChild(sheet('ads.css'));
            [['nav', 'site-crumbs'], ['div', 'mud-ad'], ['article', 'post'], ['section', 'mud-widget-related'], ['div', 'mud-ad']]
              .forEach(function (n) { document.body.appendChild(element(n[0], n[1])); });
            """;

        var view = new View("contextual", allowed: ["full", "full-skim"], width: 400, words: 900, page: page);

        view.Body.ShouldBe("site-crumbs mud-ad variant mud-widget-related mud-ad");
        view.Sheets.ShouldBe("mudtail.css ads.css variant.css"); // a stylesheet both have is not loaded again
    }

    /// <summary>A design that lists the related posts inside the post: the list outlives the post it was in.</summary>
    [Fact]
    public void Related_posts_the_design_placed_in_the_post_are_kept_after_it()
    {
        const string page = """
            document.body.appendChild(element('article', 'post')).appendChild(element('section', 'mud-widget-related'));
            document.body.appendChild(element('div', 'mud-ad'));
            """;

        new View("contextual", allowed: ["full", "full-skim"], width: 400, words: 900, page: page)
            .Body.ShouldBe("variant mud-widget-related mud-ad");
    }

    /// <summary>The site's own page (no design): its layout goes with its styles; the trail and the related posts stay.</summary>
    [Fact]
    public void A_swap_in_the_sites_own_page_puts_the_trail_and_the_related_posts_back()
    {
        const string page = """
            document.head.appendChild(sheet('own.css'));
            document.body.appendChild(element('div', 'site-staging')); document.body.appendChild(element('header', 'site-head')); document.body.appendChild(element('nav', 'site-crumbs'));
            var main = document.body.appendChild(element('main', 'main'));
            main.appendChild(element('article', 'post')); main.appendChild(element('section', 'mud-widget-related'));
            document.body.appendChild(element('footer', 'site-foot'));
            """;

        var view = new View("contextual", allowed: ["full", "full-skim"], width: 400, words: 900, page: page);

        view.Body.ShouldBe("site-staging site-head site-crumbs variant mud-widget-related site-foot");
        view.Sheets.ShouldBe("mudtail.css variant.css");
    }

    [Fact]
    public void The_question_about_the_counts_survives_the_swap_to_another_format()
    {
        var view = new View("measure", """{"c":"y"}""", allowed: ["full", "full-skim"], width: 400, words: 900);

        view.Fetched.ShouldBe("/news/a?format=full-skim");
        view.Question!.ShouldStartWith(CountsQuestion);
        view.Click("Yes").Leave().Sent.ShouldContain("\"format\":\"full-skim\"");
    }

    [Fact]
    public void Without_a_beacon_address_the_counts_are_not_agreed_to()
    {
        var view = new View("measure", beacon: false);
        view.Question!.ShouldNotContain("anonymous");

        var stored = view.Click("Yes").Leave().Stored;

        view.Sent.ShouldBeEmpty();
        new View("measure", stored).Question!.ShouldStartWith(CountsQuestion);
    }

    [Fact]
    public void Reading_preferences_can_withdraw_everything()
    {
        var view = new View("measure", """{"c":"y","m":1}""").Click("Reading preferences");
        view.Question!.ShouldContain("May we lay out articles"); // the whole question, not the counts alone

        view.Click("Clear my preferences").Leave();

        view.Stored.ShouldBeNull();
        view.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void The_counts_are_asked_about_in_Arabic()
    {
        new View("measure", """{"c":"y"}""", culture: "ar").Question!.ShouldStartWith("هل نرسل أيضًا");
    }

    /// <summary>The browser objects site-formats.js uses, no more.</summary>
    private const string FakePage = """
        var store = {}, sent = [], fetched = [], handlers = {};
        if (STORED !== null) store['site-formats'] = STORED;
        function element(tag, className) {
          var children = [];
          return {
            tagName: tag, children: children, childNodes: children, className: className || '', textContent: '', id: '', style: {}, parent: null,
            get firstChild() { return children[0] || null; },
            get nextSibling() { var a = this.parent && this.parent.children; return a && a[a.indexOf(this) + 1] || null; },
            setAttribute: function () {},
            appendChild: function (c) { return this.insertBefore(c, null); },
            insertBefore: function (c, next) {
              c.remove();
              c.parent = this;
              children.splice(next ? children.indexOf(next) : children.length, 0, c);
              return c;
            },
            remove: function () { var a = this.parent && this.parent.children; if (a) a.splice(a.indexOf(this), 1); this.parent = null; },
            append: function (c) { this.appendChild(c); },
            prepend: function () { var first = children[0]; for (var i = 0; i < arguments.length; i++) this.insertBefore(arguments[i], first); },
            after: function (c) { this.parent.insertBefore(c, this.nextSibling); },
            replaceWith: function () {
              if (this === document.body) { document.body = arguments[0]; return; }
              for (var i = 0; i < arguments.length; i++) this.parent.insertBefore(arguments[i], this);
              this.remove();
            },
            getAttribute: function (name) { return this[name]; },
            contains: function (n) { while (n && n !== this) n = n.parent; return n === this; },
            querySelector: function (s) { return this.querySelectorAll(s)[0] || null; },
            querySelectorAll: function (s) { /* .class,.class; the stylesheets, or the one with an address; body>article */
              if (s === 'body>article') return children.filter(function (c) { return c.tagName === 'article'; });
              var href = /href="([^"]*)"/.exec(s);
              if (href) return children.filter(function (c) { return c.href === href[1]; });
              return children.reduce(function (all, c) {
                var hit = s.split(',').some(function (one) { return one[0] === '.' ? c.className === one.slice(1) : c.tagName === one.split('[')[0]; });
                return all.concat(hit ? [c] : [], c.querySelectorAll(s));
              }, []);
            }
          };
        }
        function sheet(href) { var link = element('link'); link.href = href; return link; }
        function outline(node) {
          return node.children.map(function (c) { return (c.className || c.id || c.tagName) + (c.children.length ? '[' + outline(c) + ']' : ''); }).join(' ');
        }
        function find(node, test) {
          if (test(node)) return node;
          for (var i = 0; i < node.children.length; i++) { var f = find(node.children[i], test); if (f) return f; }
          return null;
        }
        var config = element('script'); config.textContent = CONFIG;
        var root = element('html'); root.scrollHeight = 2000; root.clientWidth = WIDTH;
        var document = {
          readyState: 'complete', documentElement: root, head: element('head'), body: element('body'),
          createElement: element,
          importNode: function (n) { return n; },
          getElementById: function (id) {
            return id === 'site-formats' ? config : find(document.body, function (n) { return n.id === id; });
          }
        };
        var window = {
          innerWidth: WIDTH, innerHeight: 800, scrollY: 0,
          localStorage: {
            getItem: function (k) { return k in store ? store[k] : null; },
            setItem: function (k, v) { store[k] = String(v); },
            removeItem: function (k) { delete store[k]; }
          },
          addEventListener: function (type, fn) { (handlers[type] = handlers[type] || []).push(fn); },
          removeEventListener: function (type, fn) { handlers[type] = (handlers[type] || []).filter(function (h) { return h !== fn; }); }
        };
        var location = { pathname: '/news/a', search: '' };
        var navigator = { sendBeacon: function (url, data) { sent.push(url + ' ' + data); return true; } };
        function fetch(url) {
          fetched.push(url);
          return Promise.resolve({ ok: true, text: function () { return Promise.resolve('<html></html>'); } });
        }
        function DOMParser() {}
        DOMParser.prototype.parseFromString = function () {
          var v = { head: element('head'), body: element('body') };
          v.head.appendChild(sheet('mudtail.css')); v.head.appendChild(sheet('variant.css'));
          v.body.appendChild(element('article', 'variant'));
          return v;
        };
        function fire(type) { (handlers[type] || []).slice().forEach(function (h) { h(); }); }
        function question() {
          var bar = document.getElementById('site-formats-ask');
          return bar ? bar.children[0].textContent : null;
        }
        function click(label) {
          var button = find(document.body, function (n) { return n.tagName === 'button' && n.textContent === label; });
          if (!button) throw new Error('No button ' + label);
          button.onclick({});
        }
        """;
}
