using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

public enum AudiencePage
{
    /// <summary><c>/newsletter</c>: the sign-up form.</summary>
    Signup,
    /// <summary><c>/newsletter/confirm?token=</c>: the double opt-in link of the mail.</summary>
    Confirm,
    /// <summary><c>/newsletter/unsubscribe?token=</c>: the footer link of every mail.</summary>
    Unsubscribe,
    /// <summary><c>/newsletter/ad-id?token=</c>: "stop using my email for ads" only.</summary>
    AdId
}

/// <summary>The words of the newsletter pages, English and Arabic.</summary>
public sealed record AudienceText(
    string SignupTitle, string SignupIntro, string EmailLabel, string Submit, string PrivacyLink, string AdIdNote,
    string Sent, string NeedNewsletter, string Invalid, string TooMany, string Changed, string Unavailable,
    string ConfirmTitle, string ConfirmIntro, string ConfirmButton, string Confirmed, string ConfirmedAdId, string LinkBad,
    string UnsubscribeTitle, string UnsubscribeIntro, string UnsubscribeButton, string Unsubscribed,
    string AdIdTitle, string AdIdIntro, string WithdrawButton, string Withdrawn, string OptOutLink, string Working)
{
    public static AudienceText For(string culture) => culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? Arabic : English;

    private static AudienceText English { get; } = new(
        "Newsletter", "Get our newsletter by email. We first send one email to confirm your address: nothing starts until you use its link.",
        "Email address", "Sign up", "Privacy policy", "Needs the newsletter box.",
        "Check your email: we sent a link to confirm. Nothing starts until you use it.", "Tick the newsletter box to sign up.",
        "Please check the email address and try again.", "Too many attempts. Please try again later.",
        "The wording has changed. Please reload this page and read it again.", "The newsletter is not available right now. Please try again later.",
        "Confirm your subscription", "Press the button to confirm your email address.", "Confirm",
        "Thank you, your subscription is confirmed.",
        "Your choice to use your email as an anonymous ad ID is recorded. You can withdraw it at any time with the link in our emails.",
        "This link is not valid, was already used, or has expired. You can sign up again.",
        "Unsubscribe", "You can stop the newsletter, or only stop using your email as an anonymous ad ID.",
        "Unsubscribe from the newsletter", "You are unsubscribed. We will send no more newsletters and no longer use your email for ads.",
        "Stop using my email for ads", "Your email will no longer be used as an anonymous ad ID (UID2). Your newsletter stays as it is.",
        "Only stop using my email for ads", "Done. Your email is no longer used as an ad ID. Your newsletter stays as it is.",
        "You can also opt out at the UID2 service", "Working…");

    private static AudienceText Arabic { get; } = new(
        "النشرة البريدية", "احصل على نشرتنا البريدية على بريدك الإلكتروني. نرسل أولًا رسالة واحدة لتأكيد عنوانك، ولا يبدأ شيء قبل أن تستخدم رابطها.",
        "البريد الإلكتروني", "اشترك", "سياسة الخصوصية", "تحتاج إلى خيار النشرة.",
        "تحقق من بريدك: أرسلنا رابطًا للتأكيد. لا يبدأ شيء قبل أن تستخدمه.", "حدّد خيار النشرة البريدية للاشتراك.",
        "يرجى التحقق من البريد الإلكتروني والمحاولة مرة أخرى.", "محاولات كثيرة. يرجى المحاولة لاحقًا.",
        "تغيّرت الصيغة. يرجى إعادة تحميل الصفحة وقراءتها من جديد.", "النشرة البريدية غير متاحة الآن. يرجى المحاولة لاحقًا.",
        "أكّد اشتراكك", "اضغط الزر لتأكيد بريدك الإلكتروني.", "تأكيد",
        "شكرًا لك، تم تأكيد اشتراكك.",
        "سُجّل اختيارك استخدام بريدك كمعرّف إعلاني مجهول. يمكنك سحبه في أي وقت من الرابط الموجود في رسائلنا.",
        "هذا الرابط غير صالح أو سبق استخدامه أو انتهت صلاحيته. يمكنك الاشتراك من جديد.",
        "إلغاء الاشتراك", "يمكنك إيقاف النشرة البريدية، أو إيقاف استخدام بريدك كمعرّف إعلاني مجهول فقط.",
        "إلغاء الاشتراك في النشرة", "تم إلغاء اشتراكك. لن نرسل نشرات أخرى ولن نستخدم بريدك للإعلانات.",
        "إيقاف استخدام بريدي للإعلانات", "لن يُستخدم بريدك بعد الآن كمعرّف إعلاني مجهول (UID2). يبقى اشتراكك في النشرة كما هو.",
        "إيقاف استخدام بريدي للإعلانات فقط", "تم. لم يعد بريدك يُستخدم كمعرّف إعلاني. يبقى اشتراكك في النشرة كما هو.",
        "يمكنك أيضًا إلغاء الاشتراك لدى خدمة UID2", "جارٍ التنفيذ…");
}

/// <summary>
/// The newsletter pages: server-rendered HTML with one small script (nonce-based policy) that calls the site's own
/// <c>/_audience/…</c> paths. They are never indexed, never cached, and carry no referrer (the links hold tokens). Nothing is
/// ticked; the ad-ID box can only be ticked with the newsletter box; the confirmation and the opt-out are buttons, never done
/// by opening the page, so a mail scanner that follows links changes nothing.
/// </summary>
public static partial class AudiencePages
{
    /// <summary>The address segment of the pages.</summary>
    public const string Segment = "newsletter";

    /// <summary>What a path (already split, without a language folder) is, or null.</summary>
    public static AudiencePage? Match(IReadOnlyList<string> segments) => segments switch
    {
        [Segment] => AudiencePage.Signup,
        [Segment, "confirm"] => AudiencePage.Confirm,
        [Segment, "unsubscribe"] => AudiencePage.Unsubscribe,
        [Segment, "ad-id"] => AudiencePage.AdId,
        _ => null
    };

    /// <summary>A token as the Audience service writes it: URL-safe, bounded. Anything else is shown as a bad link.</summary>
    public static bool IsToken(string? token) => token is { Length: > 0 and <= 512 } && Token().IsMatch(token);

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Token();

    /// <summary>The policy of these pages for one nonce.</summary>
    public static string Csp(string nonce) =>
        "default-src 'none'; script-src 'nonce-" + nonce + "'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    public static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    /// <param name="wording">The consent texts, for the sign-up form.</param>
    /// <param name="token">The link's token for the other pages (checked with <see cref="IsToken"/>), else null.</param>
    public static string Render(AudiencePage page, string culture, string siteName, string homeHref, string nonce, AudienceOptions options,
        AudienceWording? wording, string? token)
    {
        var text = AudienceText.For(culture);
        var lang = culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        var (title, body) = page switch
        {
            AudiencePage.Signup => (text.SignupTitle, Signup(text, wording!, options)),
            AudiencePage.Confirm => (text.ConfirmTitle, token is null ? Bad(text) : Confirm(text)),
            AudiencePage.Unsubscribe => (text.UnsubscribeTitle, token is null ? Bad(text) : Unsubscribe(text, options)),
            _ => (text.AdIdTitle, token is null ? Bad(text) : AdId(text, options))
        };
        var data = new Dictionary<string, string>
        {
            ["sent"] = text.Sent, ["needNewsletter"] = text.NeedNewsletter, ["invalid"] = text.Invalid, ["tooMany"] = text.TooMany,
            ["changed"] = text.Changed, ["unavailable"] = text.Unavailable, ["confirmed"] = text.Confirmed,
            ["confirmedAdId"] = text.ConfirmedAdId, ["linkBad"] = text.LinkBad, ["unsubscribed"] = text.Unsubscribed,
            ["withdrawn"] = text.Withdrawn, ["working"] = text.Working
        };
        var html = new StringBuilder("<!doctype html><html lang=\"").Append(lang).Append("\" dir=\"").Append(SiteText.DirectionOf(lang)).Append("\"><head>")
            .Append("<meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<meta name=\"robots\" content=\"noindex\"><meta name=\"referrer\" content=\"no-referrer\">")
            .Append("<title>").Append(Encode(title)).Append(" · ").Append(Encode(siteName)).Append("</title><style>").Append(Css).Append("</style></head><body>")
            .Append("<main class=\"aud\" id=\"aud\" data-page=\"").Append(page.ToString().ToLowerInvariant())
            .Append("\" data-lang=\"").Append(lang).Append('"');
        if (wording is not null) html.Append(" data-version=\"").Append(Encode(wording.Version)).Append('"');
        if (token is not null) html.Append(" data-token=\"").Append(Encode(token)).Append('"');
        html.Append("><p><a href=\"").Append(Encode(homeHref)).Append("\">").Append(Encode(siteName)).Append("</a></p><h1>").Append(Encode(title)).Append("</h1>")
            .Append(body).Append("<p id=\"aud-status\" role=\"status\" aria-live=\"polite\"></p></main>")
            .Append("<script type=\"application/json\" id=\"aud-text\">").Append(JsonSerializer.Serialize(data)).Append("</script>")
            .Append("<script nonce=\"").Append(nonce).Append("\">").Append(Script).Append("</script></body></html>");
        return html.ToString();
    }

    private static string Signup(AudienceText t, AudienceWording w, AudienceOptions options)
    {
        var html = new StringBuilder("<p>").Append(Encode(t.SignupIntro)).Append("</p>")
            .Append("<form id=\"aud-form\" novalidate><p><label for=\"aud-email\">").Append(Encode(t.EmailLabel)).Append("</label>")
            .Append("<input id=\"aud-email\" name=\"email\" type=\"email\" autocomplete=\"email\" inputmode=\"email\" maxlength=\"254\" required dir=\"ltr\"></p>")
            // Two separate boxes, neither ticked; the texts are exactly the ones the service records consent against.
            .Append("<p class=\"box\"><input id=\"aud-newsletter\" name=\"newsletter\" type=\"checkbox\"><label for=\"aud-newsletter\">").Append(Encode(w.Newsletter)).Append("</label></p>")
            .Append("<p class=\"box\"><input id=\"aud-adid\" name=\"adId\" type=\"checkbox\" disabled><label for=\"aud-adid\">").Append(Encode(w.AdId)).Append("</label>")
            .Append("<small> ").Append(Encode(t.AdIdNote)).Append("</small></p>")
            .Append("<p><button type=\"submit\">").Append(Encode(t.Submit)).Append("</button></p></form>");
        if (SafeLink(options.PrivacyUrl, allowSitePath: true) is { } privacy)
            html.Append("<p><a href=\"").Append(Encode(privacy)).Append("\" rel=\"noopener noreferrer\">").Append(Encode(t.PrivacyLink)).Append("</a></p>");
        return html.ToString();
    }

    private static string Confirm(AudienceText t) =>
        "<p>" + Encode(t.ConfirmIntro) + "</p><p><button type=\"button\" data-action=\"confirm\">" + Encode(t.ConfirmButton) + "</button></p>";

    private static string Unsubscribe(AudienceText t, AudienceOptions options) =>
        "<p>" + Encode(t.UnsubscribeIntro) + "</p><p><button type=\"button\" data-action=\"unsubscribe\">" + Encode(t.UnsubscribeButton) + "</button></p>"
        + "<p><button type=\"button\" data-action=\"withdraw-ad-id\">" + Encode(t.WithdrawButton) + "</button></p>" + OptOut(t, options);

    private static string AdId(AudienceText t, AudienceOptions options) =>
        "<p>" + Encode(t.AdIdIntro) + "</p><p><button type=\"button\" data-action=\"withdraw-ad-id\">" + Encode(t.WithdrawButton) + "</button></p>" + OptOut(t, options);

    private static string OptOut(AudienceText t, AudienceOptions options) =>
        SafeLink(options.Uid2OptOutUrl, allowSitePath: false) is { } url
            ? "<p><a href=\"" + Encode(url) + "\" rel=\"noopener noreferrer\">" + Encode(t.OptOutLink) + "</a></p>"
            : "";

    private static string Bad(AudienceText t) => "<p class=\"bad\">" + Encode(t.LinkBad) + "</p>";

    /// <summary>An https address (or, when allowed, a path on this site); anything else is not linked.</summary>
    private static string? SafeLink(string url, bool allowSitePath)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl) || url.Contains('"')) return null;
        if (allowSitePath && url.Length > 1 && url[0] == '/' && url[1] != '/' && url[1] != '\\') return url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 ? uri.AbsoluteUri : null;
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    private const string Css =
        "body{margin:0;font:16px/1.6 system-ui,sans-serif;background:#fff;color:#1a1a1a}.aud{max-inline-size:34rem;margin:2rem auto;padding-inline:1rem}"
        + "input[type=email]{display:block;inline-size:100%;box-sizing:border-box;padding:.5rem;font:inherit;margin-block-start:.25rem}"
        + ".box{display:flex;gap:.5rem;align-items:flex-start}.box input{margin-block-start:.4rem;flex:none}.box small{color:#555}"
        + "button{font:inherit;padding:.5rem 1rem;cursor:pointer}button[disabled]{opacity:.6}.ok{color:#116611}.bad{color:#b00020}";

    private const string Script = """
        (function(){
        var root=document.getElementById('aud'),t=JSON.parse(document.getElementById('aud-text').textContent),st=document.getElementById('aud-status'),token=root.dataset.token||'';
        function say(m,bad){st.textContent=m;st.className=bad?'bad':'ok';}
        function fail(r){say(r.status===429?t.tooMany:r.status===409?t.changed:r.status===400?t.invalid:t.unavailable,true);}
        function call(method,path,body){var o={method:method,credentials:'omit',headers:{}};if(body){o.headers['Content-Type']='application/json';o.body=JSON.stringify(body);}return fetch('/_audience/'+path,o);}
        // The reader's ad-ID record, first-party (MudTail's ads plugin reads it; same shape as MudTail core/audience.js): the hash of the
        // normalised email is made here, in the browser, and only when the ad-ID box was ticked; 'active' only after the mail link is confirmed.
        var KEY='mudtail.audience.v1',U='mudtail_uid2';
        function store(f){try{return f(window.localStorage);}catch(e){return null;}}
        function forget(){store(function(l){[KEY,U,U+'_exp',U+'_last'].forEach(function(k){l.removeItem(k);});});}
        function norm(v){v=String(v||'').trim().toLowerCase();var at=v.lastIndexOf('@');if(at<1||at===v.length-1||v.indexOf('@')!==at||/\s/.test(v))return null;var l=v.slice(0,at),d=v.slice(at+1);
          if(d==='gmail.com'||d==='googlemail.com')l=l.split('+')[0].split('.').join('');return l?l+'@'+d:null;}
        function hash(v){var n=norm(v);if(!n||!window.crypto||!crypto.subtle)return Promise.resolve(null);
          return crypto.subtle.digest('SHA-256',new TextEncoder().encode(n)).then(function(b){var s='';new Uint8Array(b).forEach(function(x){s+=String.fromCharCode(x);});return btoa(s);},function(){return null;});}
        function remember(h){store(function(l){if(h)l.setItem(KEY,JSON.stringify({state:'pending',hash:h,wording:root.dataset.version||'',at:Date.now()}));else forget();});}
        function activate(on){store(function(l){var r=JSON.parse(l.getItem(KEY)||'null');if(!on||!r||r.state!=='pending')forget();else{r.state='active';l.setItem(KEY,JSON.stringify(r));}});}
        function fire(name,detail){document.dispatchEvent(new CustomEvent(name,{detail:detail}));}
        var f=document.getElementById('aud-form');
        if(f){
          var nl=f.elements.newsletter,ad=f.elements.adId;
          var sync=function(){ad.disabled=!nl.checked;if(!nl.checked)ad.checked=false;};
          nl.addEventListener('change',sync);sync();
          f.addEventListener('submit',function(e){e.preventDefault();
            if(!nl.checked){say(t.needNewsletter,true);return;}
            var b=f.querySelector('button');b.disabled=true;say(t.working,false);
            var email=f.elements.email.value,adOn=ad.checked;
            call('POST','subscribe',{email:email,language:root.dataset.lang,newsletter:true,adId:adOn,wordingVersion:root.dataset.version})
              .then(function(r){if(r.status===202){f.hidden=true;say(t.sent,false);return (adOn?hash(email):Promise.resolve(null)).then(remember);}else{b.disabled=false;fail(r);}},function(){b.disabled=false;say(t.unavailable,true);});});
        }
        Array.prototype.forEach.call(root.querySelectorAll('button[data-action]'),function(b){
          b.addEventListener('click',function(){
            var a=b.dataset.action;Array.prototype.forEach.call(root.querySelectorAll('button'),function(x){x.disabled=true;});say(t.working,false);
            var req=a==='confirm'?call('GET','confirm?token='+encodeURIComponent(token)):call('POST',a+'?token='+encodeURIComponent(token));
            req.then(function(r){
              if(r.status===400){say(t.linkBad,true);return;}
              if(a==='confirm'&&r.status===200){return r.json().then(function(j){
                activate(!!j.adId);
                say(j.adId?t.confirmed+' '+t.confirmedAdId:t.confirmed,false);
                fire('audience:confirmed',{newsletter:!!j.newsletter,adId:!!j.adId,wordingVersion:j.wordingVersion||''});});}
              if(r.status===204){forget();say(a==='unsubscribe'?t.unsubscribed:t.withdrawn,false);
                fire(a==='unsubscribe'?'audience:unsubscribed':'audience:ad-id-withdrawn',{});return;}
              fail(r);
            },function(){say(t.unavailable,true);});
          });
        });
        })();
        """;
}
