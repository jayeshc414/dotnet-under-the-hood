// Small browser helpers called from Blazor through JS interop.
window.uth = (function () {
    var keyHandler = null;

    return {
        storage: {
            get: function (key) { try { return localStorage.getItem(key); } catch (e) { return null; } },
            set: function (key, value) { try { localStorage.setItem(key, value); } catch (e) { } },
            remove: function (key) { try { localStorage.removeItem(key); } catch (e) { } }
        },
        // Minutes the learner's clock is ahead of UTC.
        utcOffset: function () { return -new Date().getTimezoneOffset(); },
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
        // "Course outline": scroll to the outline when it is on screen, otherwise open the course drawer.
        showOutline: function () {
            var outline = document.getElementById('curriculum');
            if (outline && outline.offsetParent !== null) {
                outline.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
                var current = outline.querySelector('[aria-current="page"]') || outline.querySelector('button, a');
                if (current) { current.scrollIntoView({ block: 'nearest' }); current.focus({ preventScroll: true }); }
                return;
            }
            var menu = document.querySelector('.menu-btn');
            if (menu) { menu.click(); }
        },
        // Escape anywhere closes the course drawer or an open progress breakdown.
        installEscape: function () {
            if (window.__uthEscape) { return; }
            window.__uthEscape = true;
            document.addEventListener('keydown', function (e) {
                if (e.key !== 'Escape') { return; }
                var full = document.querySelector('.stage.full .tool-full');
                if (full && !full.contains(document.activeElement) && !document.querySelector('.stage.full').contains(document.activeElement)) { full.click(); return; }
                var drawer = document.querySelector('#course-drawer.open .drawer-close');
                if (drawer) { drawer.click(); return; }
                var open = Array.prototype.find.call(document.querySelectorAll('.cn-progress-btn[aria-expanded="true"]'),
                    function (b) { return b.offsetParent !== null; });
                if (open) { open.click(); open.focus(); }
            });
        },
        isPortrait: function () { return matchMedia('(orientation: portrait)').matches; },
        // While the stage is a full-screen overlay, the page behind it doesn't scroll and Tab stays in the stage.
        // Focus goes to the play button of a simulation, or else to the button that closes the overlay.
        lockScroll: function (selector, on) {
            document.documentElement.classList.toggle('stage-full', !!on);
            var stage = document.querySelector(selector);
            if (!stage) { return; }
            if (on) { setTimeout(function () { window.uth.trapFocus(selector, '.sim-play:not([disabled]), .tool-full'); }, 0); }
            else if (stage.__trap) { stage.removeEventListener('keydown', stage.__trap); stage.__trap = null; }
        },
        scrollTop: function () { window.scrollTo({ top: 0, behavior: 'instant' }); },
        // Another step of the same lesson. On wide screens the columns go back to their top. On smaller ones the page
        // goes to the stage, so that the picture is in view and the text starts right below it.
        showStep: function () {
            if (document.documentElement.classList.contains('stage-full')) { return; }
            Array.prototype.forEach.call(document.querySelectorAll('.shell-centre, .shell-right'), function (el) { el.scrollTop = 0; });
            if (matchMedia('(min-width: 1100px)').matches) { window.scrollTo({ top: 0, behavior: 'instant' }); return; }
            var stage = document.querySelector('.shell-centre > .stage'), bar = document.querySelector('.site-header');
            if (!stage || !bar) { return; }
            stage.style.position = 'static';   // where it stands when it isn't stuck to the header
            var top = stage.getBoundingClientRect().top + window.scrollY;
            stage.style.position = '';
            window.scrollTo({ top: top - bar.offsetHeight - 12, behavior: 'instant' });
        },
        focus: function (selector) {
            var el = document.querySelector(selector);
            if (el) { el.focus({ preventScroll: true }); }
        },
        // Bring a heading to the top of the screen, below the site header, and move focus to it.
        show: function (selector) {
            var el = document.querySelector(selector);
            if (!el) { return; }
            el.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
            el.focus({ preventScroll: true });
        },
        // Keep Tab inside an open dialog (the course drawer, a full-screen stage) and move focus into it.
        trapFocus: function (selector, focusSelector) {
            var root = document.querySelector(selector);
            if (!root) { return; }
            if (root.__trap) { root.removeEventListener('keydown', root.__trap); }
            root.__trap = function (e) {
                if (e.key !== 'Tab') { return; }
                var items = Array.prototype.filter.call(
                    root.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]), [tabindex]:not([tabindex="-1"])'),
                    function (el) { return el.offsetParent !== null; });
                if (!items.length) { return; }
                var first = items[0], last = items[items.length - 1];
                if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
                else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
            };
            root.addEventListener('keydown', root.__trap);
            var target = root.querySelector(focusSelector);
            if (target) { target.focus({ preventScroll: true }); }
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
                if (e.key === 'ArrowRight' || e.key === 'ArrowLeft' || e.key === 'r' || e.key === 'R') {
                    if (tag === 'summary') { return; }
                    if (tag === 'pre' && t.scrollWidth > t.clientWidth) { return; }   // the arrow keys scroll wide code that has focus
                    e.preventDefault();
                    dotnetRef.invokeMethodAsync('OnKey', e.key);
                } else if (e.key === ' ') {
                    // Space activates a focused button, link or disclosure as usual; elsewhere it pauses the stage.
                    if (tag === 'button' || tag === 'a' || tag === 'summary') { return; }
                    e.preventDefault();
                    dotnetRef.invokeMethodAsync('OnKey', ' ');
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
