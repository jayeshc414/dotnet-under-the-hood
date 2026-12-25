namespace Browser;

public static class Pages
{
    public static string Frame(string body, string css) => $$"""
        <!doctype html><html lang=en><head><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1"><title>Shop</title><link rel=icon href="data:,">
        <style>body{font-family:'Liberation Sans',sans-serif;margin:0;padding:24px;color:#222;background:#fff}button{font:inherit;padding:12px 28px;background:#1d5c4f;color:#fff;border:0;border-radius:8px}{{css}}</style></head><body>{{body}}</body></html>
        """;

    const string Button = "<button id=b>Order</button><p role=status id=s></p><script>b.onclick = () => { s.textContent = 'ordered'; }</script>";
    /// <summary>Nine states of the same button.</summary>
    public static string Click(string how) => how switch
    {
        "a banner lies on it" => Button + "<div style='position:fixed;inset:0;background:#0006;display:grid;place-items:center'><div style='background:#fff;padding:40px'>We use cookies</div></div>",
        "a veil for 800 ms" => Button + "<div id=v style='position:fixed;inset:0;background:#fffc'>Loading …</div><script>setTimeout(() => v.remove(), 800)</script>",
        "disabled for 800 ms" => Button + "<script>b.disabled = true; setTimeout(() => b.disabled = false, 800)</script>",
        "slides in for 800 ms" => "<style>@keyframes in{from{transform:translateX(900px)}}#b{animation:in .8s linear}</style>" + Button,
        "far below" => "<div style='height:3000px'></div>" + Button,
        "opacity 0" => "<style>#b{opacity:0}</style>" + Button,
        "white on white" => "<style>#b{color:#fff;background:#fff}</style>" + Button,
        "visibility hidden" => "<style>#b{visibility:hidden}</style>" + Button,
        _ => Button,
    };

    /// <summary>As it's written on the first day. It works, as long as everything else works.</summary>
    public const string ProductBefore = """
        <h1 id=title>Loading …</h1><p id=price></p><button id=order>Order</button><p role=status id=s></p>
        <script>
        (async () => { const r = await fetch('/api/products/7'); const p = await r.json(); title.textContent = p.name; price.textContent = p.price + ' €'; })();
        order.onclick = async () => { const r = await fetch('/api/orders', { method: 'POST' }); const o = await r.json(); s.textContent = 'Thank you! Order ' + o.id; };
        </script>
        """;
    public const string ProductAfter = """
        <h1 id=title>Loading …</h1><p id=price></p><button id=again hidden>Try again</button><button id=order disabled>Order</button><p role=status id=s></p>
        <script>
        async function ask(url, options) {
          const r = await fetch(url, { signal: AbortSignal.timeout(3000), ...options });
          if (!r.ok) throw new Error('status ' + r.status);
          return r.json();
        }
        async function load() {
          again.hidden = true;
          try { const p = await ask('/api/products/7'); title.textContent = p.name; price.textContent = p.price + ' €'; order.disabled = false; }
          catch { title.textContent = 'We can’t show this lamp right now.'; again.hidden = false; }
        }
        again.onclick = load; load();
        order.onclick = async () => {
          order.disabled = true;
          try { const o = await ask('/api/orders', { method: 'POST' }); s.textContent = 'Thank you! Order ' + o.id; }
          catch (e) { s.textContent = e.message === 'status 402' ? 'Your card was declined. Nothing was ordered.' : 'We don’t know if your order has arrived. Please look at “My orders”.'; }
          finally { order.disabled = false; }
        };
        </script>
        """;

    public const string Session = """
        <h1>Your account</h1><p role=status id=s>Signed in</p>
        <script>
        const since = Date.now();
        setInterval(() => { const left = 30 - (Date.now() - since) / 60000; s.textContent = left <= 0 ? 'Signed out' : left <= 5 ? 'Still there? ' + Math.ceil(left) + ' minutes left' : 'Signed in'; }, 1000);
        </script>
        """;

    /// <summary>A product page, and seven ways to break it.</summary>
    public static string Look(string? fault, bool alive) => $"""
        {(alive ? "<div class=banner><span>Sale! 20 % off all lamps</span></div>" : "")}
        <div class=card><img alt="A yellow lamp" width=220 height=220 src="{(fault == "the picture is missing" ? "/nowhere.png" : "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'%3E%3Crect width='100' height='100' fill='%23f3efe4'/%3E%3Cpath d='M30 50 40 15h20l10 35z' fill='%23e3b23c'/%3E%3Cpath d='M48 50h4v35h-4zM35 85h30v5H35z' fill='%23444'/%3E%3C/svg%3E")}">
        <div class=text><{(fault == "the heading is a div" ? "div class=h" : "h1")}>Lamp</{(fault == "the heading is a div" ? "div" : "h1")}><p class=price>49.90 €</p>
        <p>{(fault == "no label for the field" ? "Quantity <input id=q value=1>" : "<label for=q>Quantity</label> <input id=q value=1>")}</p><div class=actions><button id=b>Order</button></div><p role=status id=s></p>{(alive ? "<p class=now id=now></p>" : "")}</div></div>
        <script>{(fault == "the button does nothing" ? "" : "b.onclick = () => { s.textContent = 'Thank you for ' + q.value + '!'; };")}{(alive ? "const t = () => now.textContent = 'As of ' + new Date().toLocaleTimeString(); t(); setInterval(t, 200); q.focus();" : "")}</script>
        """;
    public static string LookCss(string? fault, string? font) => """
        .card{display:flex;flex-wrap:wrap;gap:24px;max-width:640px}.card img{border-radius:12px;position:relative;z-index:1}h1,.h{font-size:28px;font-weight:700;margin:0 0 8px}.price{font-size:22px;margin:0 0 16px}input{font:inherit;width:60px;padding:8px}.banner{overflow:hidden;white-space:nowrap}.banner span{display:inline-block;animation:run 4s linear infinite}@keyframes run{from{transform:translateX(0)}to{transform:translateX(400px)}}
        """ + (font is null ? "" : $"body{{font-family:'{font}',sans-serif}}") + fault switch
    {
        "white on white" => "#b{color:#fff;background:#fff}",
        "the price is behind the picture" => ".price{position:relative;left:-160px;top:20px}",
        "the button is outside on the phone" => "@media(max-width:600px){.actions{margin-left:420px}}",
        _ => ""
    };

    /// <summary>The HTML is there at once, the script a little later. Until then the button does nothing.</summary>
    public static string Late(bool disabled) => $"<h1>Lamp</h1><button id=b {(disabled ? "disabled" : "")}>Order</button><p role=status id=s></p><script>addEventListener('load', () => {{ window.loaded = performance.now(); document.addEventListener('click', () => window.clicked = performance.now() - loaded, true); const x = document.createElement('script'); x.src = '/late.js'; document.body.append(x); }})</script>";
}
