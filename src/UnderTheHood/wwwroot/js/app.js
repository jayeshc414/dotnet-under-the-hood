// Small browser helpers called from Blazor through JS interop.
window.uth = (function () {
    var keyHandler = null;

    return {
        storage: {
            get: function (key) { try { return localStorage.getItem(key); } catch (e) { return null; } },
            set: function (key, value) { try { localStorage.setItem(key, value); } catch (e) { } },
            remove: function (key) { try { localStorage.removeItem(key); } catch (e) { } }
        },
        prefersDark: function () {
            return !!(window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches);
        },
        setTheme: function (theme) {
            document.documentElement.setAttribute('data-theme', theme);
            // Match the browser chrome to the chosen theme's page colour (from tokens.css).
            var page = getComputedStyle(document.documentElement).getPropertyValue('--page').trim();
            document.querySelectorAll('meta[name="theme-color"]').forEach(function (meta) {
                if (page) { meta.setAttribute('content', page); }
            });
        },
        // Change the hash route. A real hash change fires popstate, which Blazor turns into LocationChanged.
        go: function (hash, replace) {
            if (replace) { location.replace(location.pathname + location.search + hash); }
            else if (location.hash !== hash) { location.hash = hash; }
        },
        scrollTop: function () { window.scrollTo({ top: 0, behavior: 'instant' }); },
        focus: function (selector) {
            var el = document.querySelector(selector);
            if (el) { el.focus({ preventScroll: true }); }
        },
        prefersReducedMotion: function () {
            return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
        },
        // Arrow keys step through a lesson. Ignored while typing in a field.
        registerKeys: function (dotnetRef) {
            if (keyHandler) { document.removeEventListener('keydown', keyHandler); }
            keyHandler = function (e) {
                var t = e.target;
                var tag = t && t.tagName ? t.tagName.toLowerCase() : '';
                if (tag === 'input' || tag === 'textarea' || tag === 'select' || (t && t.isContentEditable)) { return; }
                if (e.altKey || e.ctrlKey || e.metaKey) { return; }
                if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
                    e.preventDefault();
                    dotnetRef.invokeMethodAsync('OnKey', e.key);
                }
            };
            document.addEventListener('keydown', keyHandler);
        },
        unregisterKeys: function () {
            if (keyHandler) { document.removeEventListener('keydown', keyHandler); keyHandler = null; }
        },
        copyText: function (text) {
            if (navigator.clipboard) { return navigator.clipboard.writeText(text).then(function () { return true; }, function () { return false; }); }
            return Promise.resolve(false);
        },
        download: function (filename, text) {
            var blob = new Blob([text], { type: 'application/json' });
            var a = document.createElement('a');
            a.href = URL.createObjectURL(blob);
            a.download = filename;
            document.body.appendChild(a);
            a.click();
            setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 0);
        }
    };
})();
