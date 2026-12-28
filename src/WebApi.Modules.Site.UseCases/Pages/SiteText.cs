namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>The words the site itself writes, in English and Arabic, and the direction of a language.</summary>
public sealed record SiteText(string Culture, string Published, string NotFoundTitle, string NotFoundText,
    string GoneTitle, string GoneText, string UnavailableTitle, string UnavailableText)
{
    /// <summary>The home page's step of the breadcrumbs.</summary>
    public string Home { get; init; } = "";

    /// <summary>The label of the breadcrumbs' navigation.</summary>
    public string Breadcrumbs { get; init; } = "";

    /// <summary>"Corrected on {0}": the note of a post that was put out again after a correction.</summary>
    public string Corrected { get; init; } = "";

    /// <summary>What a post taken down says in place of <see cref="GoneText"/>.</summary>
    public string TakenDownText { get; init; } = "";

    /// <summary>What a post its desk unpublished says in place of <see cref="GoneText"/>.</summary>
    public string UnpublishedText { get; init; } = "";

    public string Previous { get; init; } = "";
    public string Next { get; init; } = "";

    /// <summary>"Page {0}", in the pager and in titles without Module.Seo.</summary>
    public string PageNumber { get; init; } = "";

    /// <summary>The label of the pager's navigation.</summary>
    public string Pages { get; init; } = "";

    /// <summary>The label of the language switcher.</summary>
    public string Languages { get; init; } = "";

    /// <summary>The label of the footer's links.</summary>
    public string SiteLinks { get; init; } = "";

    /// <summary>The label of the header's menu.</summary>
    public string Sections { get; init; } = "";

    /// <summary>The label of the button that opens a section's sub-sections in the menu ({0}: the section).</summary>
    public string MoreIn { get; init; } = "";

    /// <summary>What a section in the menu says while it has no posts.</summary>
    public string NoPosts { get; init; } = "";

    /// <summary>The label of the sidebar's landmark.</summary>
    public string Sidebar { get; init; } = "";

    /// <summary>The ribbon of a site that may not be indexed.</summary>
    public string Staging { get; init; } = "";

    /// <summary>The word before a post's authors.</summary>
    public string By { get; init; } = "";

    /// <summary>What separates names in a sentence.</summary>
    public string Comma { get; init; } = ", ";

    /// <summary>The correction note of a post corrected at <paramref name="at"/> (a date, in Western digits).</summary>
    public string CorrectedOn(DateTimeOffset at) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Corrected, at.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>What a gone page says for the reason it is gone.</summary>
    public string GoneBecause(string? reason) => reason switch
    {
        "takedown" => TakenDownText,
        "unpublished" => UnpublishedText,
        _ => GoneText
    };

    public string PageOf(int number) => string.Format(System.Globalization.CultureInfo.InvariantCulture, PageNumber, number);

    private static SiteText English { get; } = new("en", "Published",
        "Page not found", "There is no page at this address.",
        "No longer available", "This page has been removed.",
        "Temporarily unavailable", "Please try again in a moment.")
    {
        Home = "Home", Breadcrumbs = "Breadcrumbs", Previous = "Previous", Next = "Next", PageNumber = "Page {0}",
        Pages = "Pages", Languages = "Languages", SiteLinks = "Site links", Sections = "Sections", MoreIn = "Sub-sections of {0}", NoPosts = "There are no posts in this section yet.", Sidebar = "Sidebar", Staging = "Staging: not indexed by search engines",
        By = "By", Corrected = "Corrected on {0}", TakenDownText = "This page was taken down.", UnpublishedText = "This page is no longer published."
    };

    private static SiteText Arabic { get; } = new("ar", "تاريخ النشر",
        "الصفحة غير موجودة", "لا توجد صفحة في هذا العنوان.",
        "لم تعد متاحة", "تمت إزالة هذه الصفحة.",
        "غير متاحة مؤقتًا", "يرجى المحاولة مرة أخرى بعد قليل.")
    {
        Home = "الرئيسية", Breadcrumbs = "مسار التنقل", Previous = "السابق", Next = "التالي", PageNumber = "صفحة {0}",
        Pages = "الصفحات", Languages = "اللغات", SiteLinks = "روابط الموقع", Sections = "الأقسام", MoreIn = "الأقسام الفرعية في {0}", NoPosts = "لا توجد مواد في هذا القسم بعد.", Sidebar = "الشريط الجانبي", Staging = "نسخة تجريبية: لا تفهرسها محركات البحث",
        By = "بقلم", Comma = "، ", Corrected = "تم تصحيح هذا الخبر بتاريخ {0}", TakenDownText = "تم سحب هذه الصفحة.", UnpublishedText = "لم تعد هذه الصفحة منشورة."
    };

    /// <summary>A language's own name, for the language switcher; the tag when the site does not know it.</summary>
    public static string NameOf(string language) => LanguageOf(language) switch
    {
        "ar" => "العربية",
        "en" => "English",
        "fr" => "Français",
        "es" => "Español",
        "de" => "Deutsch",
        "tr" => "Türkçe",
        "ur" => "اردو",
        "fa" => "فارسی",
        "he" => "עברית",
        _ => language
    };

    /// <summary>Arabic for an Arabic language, English for every other.</summary>
    public static SiteText For(string culture) => LanguageOf(culture) == "ar" ? Arabic : English;

    /// <summary>"rtl" for Arabic, Hebrew, Persian, Urdu and the other right-to-left languages.</summary>
    public static string DirectionOf(string culture) =>
        LanguageOf(culture) is "ar" or "he" or "fa" or "ur" or "ps" or "sd" or "ug" or "yi" or "dv" or "ckb" ? "rtl" : "ltr";

    /// <summary>
    /// The language of a page of a post: the translation served, else (the post's own language, which the source does not
    /// name) one that fits its script: the default culture when it is written the same way, else Arabic or English.
    /// </summary>
    public static string CultureOf(string? servedLanguage, string sample, string defaultCulture)
    {
        if (SiteAddress.IsCulture(servedLanguage)) return servedLanguage!;
        int arabic = 0, other = 0;
        foreach (var c in sample)
        {
            if (!char.IsLetter(c)) continue;
            // Arabic, its supplements and its presentation forms.
            if (IsArabic(c)) arabic++;
            else other++;
        }
        var rtl = arabic > other;
        var fallback = SiteAddress.IsCulture(defaultCulture) ? defaultCulture : "en";
        return DirectionOf(fallback) == (rtl ? "rtl" : "ltr") ? fallback : rtl ? "ar" : "en";
    }

    // The Arabic block, its supplement and extension, and the two blocks of presentation forms.
    private static bool IsArabic(int code) =>
        code is >= 0x0600 and <= 0x06FF or >= 0x0750 and <= 0x077F or >= 0x08A0 and <= 0x08FF
            or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF;

    private static string LanguageOf(string culture) => culture.Split('-', 2)[0].ToLowerInvariant();
}
