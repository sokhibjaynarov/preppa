using System.Net;
using Preppa.Domain.Users;

namespace Preppa.Api.Billing.Online;

/// <summary>What a /pay page says when it does not redirect to a checkout (step 19c).</summary>
public enum PayPageKind
{
    NotFound,
    Paid,
    Cancelled,
    Wait,
    Unavailable,
    TooMany,
}

/// <summary>
/// The /pay page texts in uz, ru and en. They live in code, not in <c>message_templates</c>: they are a web page of the
/// API, not a bot text (<c>PayPagesTests</c> checks every language).
/// </summary>
public static class PayPageTexts
{
    public static (string Title, string Text) For(PayPageKind kind, Language language) => (kind, language) switch
    {
        (PayPageKind.NotFound, Language.Ru) => ("Ссылка не работает", "Эта ссылка на оплату неверна или устарела. Воспользуйтесь последним сообщением бота."),
        (PayPageKind.NotFound, Language.En) => ("Link not working", "This payment link is wrong or out of date. Use the latest message from the bot."),
        (PayPageKind.NotFound, _) => ("Havola ishlamaydi", "Bu to'lov havolasi noto'g'ri yoki eskirgan. Botdagi oxirgi xabardan foydalaning."),

        (PayPageKind.Paid, Language.Ru) => ("Оплачено", "Этот счёт оплачен. Спасибо!"),
        (PayPageKind.Paid, Language.En) => ("Paid", "This invoice is paid. Thank you!"),
        (PayPageKind.Paid, _) => ("To'langan", "Bu hisob-faktura to'langan. Rahmat!"),

        (PayPageKind.Cancelled, Language.Ru) => ("Отменён", "Этот счёт отменён, оплачивать его не нужно."),
        (PayPageKind.Cancelled, Language.En) => ("Cancelled", "This invoice is cancelled; there is nothing to pay."),
        (PayPageKind.Cancelled, _) => ("Bekor qilingan", "Bu hisob-faktura bekor qilingan, uni to'lash shart emas."),

        (PayPageKind.Wait, Language.Ru) => ("Подождите", "Оплата готовится. Нажмите кнопку ещё раз через несколько секунд."),
        (PayPageKind.Wait, Language.En) => ("One moment", "The payment is being prepared. Tap the button again in a few seconds."),
        (PayPageKind.Wait, _) => ("Bir oz kuting", "To'lov tayyorlanmoqda. Bir necha soniyadan keyin tugmani yana bosing."),

        (PayPageKind.Unavailable, Language.Ru) => ("Платёжный сервис не ответил", "Попробуйте чуть позже или оплатите картой."),
        (PayPageKind.Unavailable, Language.En) => ("The payment service did not respond", "Try again a little later or pay by card."),
        (PayPageKind.Unavailable, _) => ("To'lov xizmati javob bermadi", "Birozdan keyin urinib ko'ring yoki karta orqali to'lang."),

        (PayPageKind.TooMany, Language.Ru) => ("Слишком много попыток", "Попробуйте через минуту."),
        (PayPageKind.TooMany, Language.En) => ("Too many attempts", "Try again in a minute."),
        (PayPageKind.TooMany, _) => ("Juda ko'p urinish", "Bir daqiqadan keyin yana urinib ko'ring."),

        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

/// <summary>A small self-contained HTML page (no script, no external resource; the endpoint sends a strict CSP).</summary>
public static class PayPages
{
    public static string Render(PayPageKind kind, Language language)
    {
        var (title, text) = PayPageTexts.For(kind, language);
        var lang = language.ToString().ToLowerInvariant();
        return $$$"""
            <!doctype html>
            <html lang="{{{lang}}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex">
            <title>Preppa · {{{WebUtility.HtmlEncode(title)}}}</title>
            <style>
            body{margin:0;font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;background:#f6f4ef;color:#1f1d1a;display:flex;min-height:100vh;align-items:center;justify-content:center}
            main{max-width:28rem;margin:1.5rem;padding:2rem;background:#fff;border-radius:1rem;box-shadow:0 1px 3px rgba(0,0,0,.08)}
            h1{font-size:1.375rem;margin:0 0 .75rem}
            p{font-size:1rem;line-height:1.5;margin:0}
            @media (prefers-color-scheme:dark){body{background:#1a1917;color:#f2efe9}main{background:#262421;box-shadow:none}}
            </style>
            </head>
            <body>
            <main>
            <h1>{{{WebUtility.HtmlEncode(title)}}}</h1>
            <p>{{{WebUtility.HtmlEncode(text)}}}</p>
            </main>
            </body>
            </html>
            """;
    }
}
