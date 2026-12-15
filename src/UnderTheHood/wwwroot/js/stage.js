// Under the Hood .NET: the diagram stage's motion system.
// Animates only transform-type properties (translate, scale) and opacity with the Web Animations API.
// Driven from C# (DiagramView + StagePlayer), which passes the diff between the old and new scene.

const PAUSE_KEY = 'uth.paused';

const reduced = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

function token(el, name, fallback) {
    const v = getComputedStyle(el).getPropertyValue(name).trim();
    return v || fallback;
}

function ms(el, name, fallback) {
    const v = parseFloat(token(el, name, ''));
    return Number.isFinite(v) ? v : fallback;
}

export function isPaused() {
    try { return localStorage.getItem(PAUSE_KEY) === '1'; } catch { return false; }
}

// Pause or resume everything that moves on the page: WAAPI and CSS animations, and SVG packets.
export function setPaused(paused) {
    try { localStorage.setItem(PAUSE_KEY, paused ? '1' : '0'); } catch { /* private mode */ }
    applyPause(paused);
}

export function applyPause(paused) {
    document.getAnimations().forEach(a => { if (paused) { a.pause(); } else if (a.playState === 'paused') { a.play(); } });
    document.querySelectorAll('svg[role="img"]').forEach(svg => {
        if (svg.pauseAnimations) { paused ? svg.pauseAnimations() : svg.unpauseAnimations(); }
    });
}

// Replay: stop whatever is running in this stage so the rewound frame shows without motion.
export function cancel(rootSelector) {
    const root = document.querySelector(rootSelector);
    if (!root) { return; }
    root.getAnimations({ subtree: true }).forEach(a => a.cancel());
}

// Plays one step change. diff = { exits, moves, enters, metrics: [{ index, value }] }.
export function play(rootSelector, diffJson) {
    const diff = typeof diffJson === 'string' ? JSON.parse(diffJson) : diffJson;
    const root = document.querySelector(rootSelector);
    if (!root) { return; }
    const paused = isPaused();
    const calm = reduced();
    const made = [];
    const stagger = ms(root, '--stagger', 90);
    const enterDur = ms(root, '--d-enter', 560);
    const spring = token(root, '--ease-spring', 'ease-out');
    const easeOut = token(root, '--ease-out', 'ease-out');

    let order = 0;
    let lastNodeEnd = 0;
    for (const id of diff.enters || []) {
        const el = root.querySelector(`[data-id="${CSS.escape(id)}"]`);
        if (!el) { continue; }
        if (calm) {
            made.push(el.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 150, fill: 'backwards' }));
            continue;
        }
        if (el.classList.contains('dg-link')) {
            // M1: links draw after both ends, through the reveal mask.
            const reveal = el.querySelector('.dg-reveal');
            const delay = lastNodeEnd;
            if (reveal) {
                made.push(reveal.animate([{ strokeDashoffset: 1 }, { strokeDashoffset: 0 }],
                    { duration: 420, delay, easing: easeOut, fill: 'backwards' }));
            }
            const label = el.querySelector('.dg-arrow-label');
            if (label) {
                made.push(label.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 260, delay: delay + 300, fill: 'backwards' }));
            }
            continue;
        }
        const delay = order++ * stagger;
        if (el.classList.contains('dg-tag')) {
            // Tags follow 80 ms later, with a small lift.
            made.push(el.animate([{ opacity: 0, translate: '0 4px' }, { opacity: 1, translate: '0 0' }],
                { duration: 260, delay: delay + 80, easing: easeOut, fill: 'backwards' }));
            lastNodeEnd = Math.max(lastNodeEnd, delay + 80 + 260);
        } else {
            made.push(el.animate([
                { opacity: 0, translate: '0 -14px', scale: 0.92 },
                { opacity: 1, translate: '0 0', scale: 1 }],
                { duration: enterDur, delay, easing: spring, fill: 'backwards' }));
            lastNodeEnd = Math.max(lastNodeEnd, delay + enterDur * 0.7);
        }
    }

    for (const m of diff.metrics || []) {
        const card = root.querySelectorAll('.stage-metrics .metric')[m.index];
        if (!card) { continue; }
        made.push(...metric(card, m.value, calm));
    }

    if (paused) {
        // While paused, new content appears in its final state with no motion.
        made.forEach(a => a.finish());
    }
}

// M4: tone bar fades in, a ring flashes, and the number scrambles before settling on the real value.
function metric(card, value, calm) {
    const out = [];
    if (calm) {
        out.push(card.animate([{ opacity: 0.4 }, { opacity: 1 }], { duration: 150 }));
        return out;
    }
    out.push(card.animate([
        { boxShadow: '0 0 0 3px color-mix(in srgb, var(--ok) 0%, transparent)' },
        { boxShadow: '0 0 0 3px color-mix(in srgb, var(--ok) 45%, transparent)' },
        { boxShadow: '0 0 0 3px color-mix(in srgb, var(--ok) 0%, transparent)' }], { duration: 700 }));
    out.push(card.animate([{ borderLeftColor: 'transparent' }, {}], { duration: 200 }));

    const scramble = card.querySelector('.mv-scramble');
    if (!scramble || isPaused()) { return out; }
    const digits = Math.max(1, Math.min(4, (String(value).match(/\d/g) || ['0']).length));
    card.classList.add('scrambling');
    const started = performance.now();
    const tick = () => {
        if (performance.now() - started >= 900 || isPaused()) {
            card.classList.remove('scrambling');
            scramble.textContent = '';
            return;
        }
        const n = Math.floor(Math.random() * Math.pow(10, digits));
        scramble.textContent = (Math.random() < 0.3 ? '−' : '') + n;
        setTimeout(tick, 40);
    };
    tick();
    return out;
}
