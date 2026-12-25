// The web page's opening intro, the first-visit guide and the small motion that CSS alone can't do. Intro and motion have a switch
// at the bottom of the menu and start switched off for anyone whose system asks for less motion.
const read = key => { try { return localStorage.getItem(key); } catch { return null; } };
const write = (key, on) => { try { localStorage.setItem(key, on ? 'on' : 'off'); } catch { } };
const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
const saved = key => { const v = read(key); return v === null ? !calm : v === 'on'; };

let motion = saved('sain.motion');
let intro = saved('sain.intro');
let korean = true;
let started = false;
let closeIntro = null;

const say = (ko, en) => korean ? ko : en;

function sync() {
    document.documentElement.classList.toggle('sx-still', !motion);
    document.querySelectorAll('[data-sx-switch]').forEach(b => {
        const on = b.dataset.sxSwitch === 'motion' ? motion : intro;
        b.classList.toggle('on', on);
        b.setAttribute('aria-checked', String(on));
    });
}

/** Called by every SainShell when it first renders and after a language switch. The intro plays once per page load. */
export function ready(isKorean) {
    korean = isKorean;
    sync();
    if (tour?.el) showStep(tour.step, 1); // In the new language, or closed on another page.
    if (started) return;
    started = true;
    if (intro) play(welcome);
    else welcome();
}

function note(text) {
    const el = document.createElement('div');
    el.className = 'sx-toast';
    el.setAttribute('role', 'status');
    el.textContent = text;
    document.body.append(el);
    setTimeout(() => el.remove(), 4500);
}

// A small scene seen from the side. A dot creeps to the right, stopping to look. Bots jump out in single file from the right,
// shooting as they come; the dot starts, runs back the way it came and leaps up into the empty place of the full stop in the "Z." mark above. The bots
// have lost it: they look round and walk off to the left, still in single file, while the name opens to the right. At the end the name
// slips back into the mark, which returns to the middle and comes closer as it all fades.
const Z = 'M50 44H206V86L120 172H146V212H50V170L136 84H50Z';
// Milliseconds from the start.
const SEEN = 1650, RUN = 2100, LEAP = 2920, LAND = 3300, SEARCH = 3750, GONE = 5250, OPEN = 3800, GATHER = 5300, FADE = 6100, END = 7600;
const BOTS = 4;
/** When a bot shoots: [time, bot]. */
const SHOTS = [[1800, 0], [1890, 1], [1960, 0], [2050, 2], [2110, 1], [2190, 0], [2250, 3], [2330, 1], [2400, 0], [2470, 2], [2540, 0], [2620, 3], [2690, 1], [2760, 0], [2850, 2]];

/**
 * Where everything is, as steps away from where the dot ends (lane = how far below that the ground is).
 * dot: [time, x, y, width, height, easing], the size as a share of the full stop's; bot(k, time): x of a bot; far: where the scene ends on both sides.
 */
function scene(width, lane) {
    const far = Math.min(width / 2 + 30, 470), seen = far * .1, back = -far * .36, big = 1.6;
    const dot = [];
    const add = (time, x, y = 0, wide = 1, high = 1, easing = 'ease-in-out') => dot.push([time, x, lane + y, big * wide, big * high, easing]);
    // Three careful stretches, each ending in a stop to look.
    add(0, -far);
    [[420, -far * .66], [960, -far * .28], [1480, seen]].forEach(([time, x], n) => {
        add(time - 200, x - far * .1, 0, 1.12, .9);
        add(time, x, 0, .94, 1.08);
        if (n < 2) add(time + 170, x, 0, 1, 1);
    });
    // The start: up in the air, down flat, a shiver.
    add(SEEN, seen, 0, 1, 1, 'ease-out');
    add(SEEN + 120, seen - 6, -34, .84, 1.24, 'ease-in');
    add(SEEN + 250, seen - 10, 0, 1.26, .74, 'ease-out');
    for (let i = 0; i < 4; i++) add(SEEN + 300 + i * 35, seen - 10 + (i % 2 ? 3 : -3), 0, .96, 1.06, 'linear');
    // Back the way it came, in short hops.
    const hops = 5, step = (LEAP - 110 - RUN) / hops;
    for (let i = 0; i < hops; i++) {
        const x = n => seen - 10 + (back - seen + 10) * (n / hops);
        add(RUN + step * i, x(i), 0, 1.14, .88, 'ease-out');
        add(RUN + step * (i + .5), x(i + .5), -13, 1.06, .98, 'ease-in');
    }
    add(LEAP - 110, back, 0, 1.1, .9, 'ease-out');
    add(LEAP, back, 0, 1.4, .6, 'linear');
    for (let i = 1; i <= 10; i++) {
        const f = i / 10, size = big + (1 - big) * f, thin = 1 - .22 * Math.sin(f * Math.PI);
        dot.push([LEAP + (LAND - LEAP) * f, back * (1 - f) ** 1.15, lane * (1 - f) ** 2, size * thin, size / thin, 'linear']);
    }
    const gap = Math.max(100, far * .3);
    const bot = (k, time) => {
        const line = seen + gap + k * 42, out = SEEN - 40 + k * 95, part = (from, to) => Math.max(0, Math.min(1, (time - from) / (to - from)));
        const chase = part(RUN + 60, LEAP + 130) * (seen - back) * .6;
        // On past the left end, so that the last one is out of sight too.
        const leave = part(SEARCH, GONE) ** 1.25 * (seen + gap - (seen - back) * .6 + (BOTS - 1) * 42 + far + 10);
        return line + (1 - part(out, out + 200)) ** 3 * 190 - chase - leave;
    };
    /** The dot's [x, y] at any time. */
    const at = time => {
        const n = Math.max(1, dot.findIndex(d => d[0] >= time)), a = dot[n - 1], b = dot[n], f = Math.max(0, Math.min(1, (time - a[0]) / (b[0] - a[0] || 1)));
        return [a[1] + (b[1] - a[1]) * f, a[2] + (b[2] - a[2]) * f];
    };
    return { dot, bot, at, seen, lane, far };
}

// Soft steps, the start, the bots, the shots, the leap (each from the side it happens on), a thud, a short whoosh and a low hum. Made on the spot, no file. A browser
// that blocks sound before the first click just stays silent.
function sound(play, width) {
    const Context = window.AudioContext || window.webkitAudioContext;
    if (!Context) return () => { };
    let c;
    try { c = new Context(); } catch { return () => { }; }
    const out = c.createGain(), t0 = c.currentTime + .03, land = t0 + LAND / 1000, open = t0 + OPEN / 1000;
    out.gain.value = .45;
    out.connect(c.destination);
    const curve = (param, start, pairs) => { param.setValueAtTime(pairs[0][1], start); pairs.slice(1).forEach(([t, v]) => param.linearRampToValueAtTime(v, start + t)); };

    /** One short sound that slides from one pitch to another. */
    const note = (type, time, from, to, length, volume, x) => {
        const at = t0 + time / 1000, tone = c.createOscillator(), level = c.createGain(), side = c.createStereoPanner();
        tone.type = type;
        tone.frequency.setValueAtTime(from, at);
        tone.frequency.exponentialRampToValueAtTime(to, at + length);
        curve(level.gain, at, [[0, 0], [.006, volume], [length, 0]]);
        side.pan.value = Math.max(-1, Math.min(1, x / width * 2));
        tone.connect(level).connect(side).connect(out);
        tone.start(at);
        tone.stop(at + length + .02);
    };
    [120, 260, 400, 660, 800, 940, 1200, 1340, 1470].forEach(time => note('sine', time, 210, 120, .07, .3, play.at(time)[0]));
    for (let k = 0; k < BOTS; k++) note('sawtooth', SEEN - 20 + k * 95, 150, 70, .12, .2, play.bot(k, RUN));
    note('triangle', SEEN + 20, 620, 700, .09, .45, play.seen);
    note('triangle', SEEN + 120, 930, 1050, .2, .45, play.seen);
    for (let time = RUN; time < LEAP - 60; time += 82) note('sine', time, 330, 170, .05, .36, play.at(time)[0]);
    SHOTS.forEach(([time, who]) => note('square', time, 900 - who * 70, 150, .08, .15, play.bot(who, time)));
    note('sine', LEAP, 240, 980, (LAND - LEAP) / 1000, .4, 0);
    for (let time = SEARCH + 60, k = 0; time < GONE - 250; time += 105, k++) note('sine', time, 120, 70, .06, .22 * (1 - (time - SEARCH) / (GONE - SEARCH)), play.bot(k % BOTS, time));

    const thud = c.createOscillator(), weight = c.createGain();
    thud.frequency.setValueAtTime(105, land);
    thud.frequency.exponentialRampToValueAtTime(34, land + .5);
    curve(weight.gain, land, [[0, 0], [.008, 1], [.12, .5], [.6, 0]]);
    thud.connect(weight).connect(out);
    thud.start(land);
    thud.stop(land + .65);

    const air = c.createBufferSource(), band = c.createBiquadFilter(), breath = c.createGain();
    air.buffer = c.createBuffer(1, c.sampleRate, c.sampleRate);
    const grains = air.buffer.getChannelData(0);
    for (let i = 0; i < grains.length; i++) grains[i] = Math.random() * 2 - 1;
    band.type = 'bandpass';
    curve(band.frequency, open, [[0, 420], [.45, 1500]]);
    curve(breath.gain, open, [[0, 0], [.15, .32], [.5, 0]]);
    air.connect(band).connect(breath).connect(out);
    air.start(open);
    air.stop(open + .55);

    // A low fifth that swells as the mark comes closer.
    [[65.4, .3], [98, .16]].forEach(([pitch, volume]) => {
        const hum = c.createOscillator(), swell = c.createGain(), start = t0 + GATHER / 1000;
        hum.frequency.value = pitch;
        curve(swell.gain, start, [[0, 0], [.9, volume], [(END - GATHER) / 1000, 0]]);
        hum.connect(swell).connect(out);
        hum.start(start);
        hum.stop(t0 + END / 1000);
    });

    return () => {
        out.gain.setTargetAtTime(0, c.currentTime, .12);
        setTimeout(() => c.close().catch(() => { }), 700);
    };
}

/** Plays the intro; "then" runs once it is gone, however it ended. */
function play(then) {
    if (closeIntro) closeIntro(true);
    closeTour();
    const el = document.createElement('div');
    el.id = 'sxIntro';
    el.setAttribute('role', 'dialog');
    el.setAttribute('aria-label', 'SAIN ZZAP');
    el.innerHTML = `<i class="ground"></i>${'<i class="bot"></i>'.repeat(BOTS)}${'<i class="flash"></i><i class="shot"></i>'.repeat(SHOTS.length)}<div class="row"><svg viewBox="0 0 256 256" aria-hidden="true"><rect class="ring" width="256" height="256" rx="56"/><g class="tile"><rect class="box" width="256" height="256" rx="56"/><g class="letter" transform="translate(36 36) scale(.72)"><path d="${Z}"/><circle class="gap" cx="184" cy="190" r="21"/><circle class="dot" cx="184" cy="190" r="23"/></g></g></svg>
<div class="word">SAIN <span>ZZAP<small>(Bootleg)</small></span></div></div>
<i class="fly"></i>
<div class="foot"><span>${say('누르면 건너뜁니다', 'Click to skip')}</span><button type="button">${say('다음부터 인트로 안 보기', "Don't show this again")}</button></div>`;
    document.body.append(el);
    const find = s => el.querySelector(s), row = find('.row'), mark = find('svg'), word = find('.word'), fly = find('.fly');
    const move = (target, frames, delay, duration, easing = 'linear') => target.animate(frames, { delay, duration, easing, fill: 'both' });
    const settle = 'cubic-bezier(.2, .8, .25, 1)';

    // Closed, the mark alone sits in the middle; the row slides left by half of what opens.
    const shift = (word.getBoundingClientRect().right - mark.getBoundingClientRect().right) / 2;
    const closed = 'inset(-20% 100% -80% 0)', opened = 'inset(-20% 0% -80% 0)';
    const spot = find('.dot').getBoundingClientRect(), at = [spot.left + shift, spot.top];
    const icon = mark.getBoundingClientRect(), ground = icon.bottom + Math.max(84, Math.min(130, innerHeight * .15));
    const story = scene(innerWidth, ground - at[1] - spot.width);
    const place = (target, size) => Object.assign(target.style, { left: `${at[0] + (spot.width - size) / 2}px`, top: `${at[1] + (spot.width - size) / 2}px`, width: `${size}px`, height: `${size}px` });

    move(row, [{ transform: `translateX(${shift}px)` }, { transform: 'none' }], OPEN, 620, settle);
    move(word, [{ clipPath: closed, transform: 'translateX(-24px)' }, { clipPath: opened, transform: 'none' }], OPEN, 620, settle);

    find('.ground').style.top = `${ground}px`;
    move(find('.ground'), [{ opacity: 0 }, { opacity: 1, offset: .12 }, { opacity: 1, offset: .9 }, { opacity: 0 }], 0, GONE);

    place(fly, spot.width);
    move(fly, story.dot.map(([time, x, y, wide, high, easing]) => ({ offset: time / LAND, easing, transform: `translate(${x.toFixed(1)}px, ${y.toFixed(1)}px) scale(${wide.toFixed(3)}, ${high.toFixed(3)})` })), 0, LAND);
    // Over the amber box the dot has to be dark to be seen.
    const inside = story.dot.find(([time, , y]) => time > LEAP && at[1] + y + spot.width / 2 < icon.bottom)[0];
    move(fly, [{ backgroundColor: 'var(--primary)' }, { backgroundColor: 'var(--bg)' }], inside - 20, 40);
    fly.animate([{ opacity: 1 }, { opacity: 0 }], { delay: LAND + 10, duration: 1, fill: 'forwards' }); // the mark's own dot takes over

    const size = spot.width * 1.6, stand = story.lane - (size - spot.width) / 2;
    el.querySelectorAll('.bot').forEach((bot, k) => {
        place(bot, size);
        const from = SEEN - 40 + k * 95, frames = [];
        for (let time = from; time < GONE; time += 40) frames.push(time);
        frames.push(GONE);
        move(bot, frames.map(time => {
            const x = story.bot(k, time), lost = time > LEAP + 130 && time < SEARCH;
            const hop = time > RUN && !lost ? Math.abs(Math.sin(time / 50 + k)) * 5 : 0, look = lost ? Math.sin((time - LEAP) / 95 + k * 1.3) * 32 : 0;
            return { offset: (time - from) / (GONE - from), opacity: Math.max(0, Math.min(1, (x + story.far) / 120)), transform: `translate(${x.toFixed(1)}px, ${(stand - hop).toFixed(1)}px) rotate(${(look - 90).toFixed(1)}deg)` };
        }), from, GONE - from);
        bot.animate([{ visibility: 'hidden' }, { visibility: 'hidden' }], from);
    });
    const flashes = el.querySelectorAll('.flash');
    el.querySelectorAll('.shot').forEach((shot, k) => {
        place(shot, spot.width);
        place(flashes[k], size);
        const [time, who] = SHOTS[k], from = [story.bot(who, time), story.lane - 4], aim = story.at(time + 80);
        // Always just over its head.
        const over = story.lane - spot.width * (2 + k % 3 * .5), angle = Math.atan2(Math.min(aim[1], over) - from[1], aim[0] - from[0]), reach = Math.hypot(aim[0] - from[0], over - from[1]) + 240;
        const point = d => `translate(${from[0] + Math.cos(angle) * d}px, ${from[1] + Math.sin(angle) * d}px) rotate(${angle}rad)`;
        shot.animate([{ transform: point(size * .7), opacity: 1 }, { transform: point(reach * .75), opacity: 1, offset: .75 }, { transform: point(reach), opacity: 0 }], { delay: time, duration: 260 });
        flashes[k].animate([{ transform: `${point(size * .75)} scale(.5)`, opacity: 1 }, { transform: `${point(size * .85)} scale(1.15)`, opacity: 1, offset: .4 }, { transform: `${point(size * .85)} scale(.7)`, opacity: 0 }], { delay: time, duration: 110 });
    });

    // The mark waits with an empty place for the full stop.
    move(find('.tile'), [{ transform: 'scale(.6)', opacity: 0 }, { transform: 'none', opacity: 1 }], 150, 420, settle);
    find('.dot').animate([{ opacity: 0 }, { opacity: 0 }], LAND);
    find('.ring').animate([{ opacity: .9, transform: 'none' }, { opacity: 0, transform: 'scale(2.1)' }], { delay: LAND, duration: 700, easing: 'ease-out' });
    mark.animate([{ transform: 'none' }, { transform: 'translate(-12px, -5px) rotate(-7deg) scale(1.05)', offset: .25 }, { transform: 'translate(4px, 1px) rotate(3deg)', offset: .6 }, { transform: 'none' }], { delay: LAND, duration: 420 });

    const back = { delay: GATHER, duration: 900, easing: 'cubic-bezier(.6, 0, .2, 1)', fill: 'forwards' };
    word.animate([{ clipPath: opened, transform: 'none' }, { clipPath: closed, transform: 'translateX(-24px)' }], back);
    row.animate([{ transform: 'none' }, { transform: `translateX(${shift}px)` }], back);
    mark.animate([{ transform: 'none' }, { transform: 'scale(1.7)' }], { delay: FADE, duration: END - FADE, easing: 'cubic-bezier(.3, 0, .3, 1)', fill: 'forwards' });
    el.animate([{ opacity: 1 }, { opacity: 0 }], { delay: FADE + 150, duration: END - FADE - 150, easing: 'ease-in-out', fill: 'forwards' });

    const hush = sound(story, innerWidth);
    let done = false;
    const close = now => {
        if (done) return;
        done = true;
        closeIntro = null;
        clearTimeout(timer);
        clearTimeout(gather);
        hush();
        if (now === true) { el.remove(); then?.(); return; }
        el.style.pointerEvents = 'none';
        el.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 450, fill: 'forwards' });
        setTimeout(() => { el.remove(); then?.(); }, 470);
    };
    closeIntro = close;
    // From here the page underneath can already be used.
    const gather = setTimeout(() => { el.style.pointerEvents = 'none'; }, FADE);
    // A timer, not the animation's end, so the page can never stay covered.
    const timer = setTimeout(() => close(true), END);
    el.addEventListener('click', e => {
        if (e.target.closest('button')) {
            intro = false;
            write('sain.intro', false);
            sync();
            note(say('인트로를 껐습니다. 왼쪽 메뉴 맨 아래에서 다시 켤 수 있습니다.', 'Intro off. You can turn it back on at the bottom of the menu.'));
        }
        close();
    });
}

document.addEventListener('keydown', e => {
    if (!closeIntro || !['Escape', 'Enter', ' '].includes(e.key) || e.target.closest?.('#sxIntro button')) return;
    e.preventDefault();
    closeIntro();
});

document.addEventListener('click', e => {
    const b = e.target.closest?.('[data-sx-switch]');
    if (b) {
        const on = b.getAttribute('aria-checked') !== 'true';
        if (b.dataset.sxSwitch === 'motion') { motion = on; write('sain.motion', on); }
        else { intro = on; write('sain.intro', on); if (on) play(); }
        sync();
        return;
    }
    if (e.target.closest?.('[data-sx-tour]')) { openTour(); return; }
    if (e.target.closest?.('.sx-brand')) play();
});

// ---- The guide: five short cards that point at the page. It opens by itself on the first visit, and from the ? button.
const TOUR = '1';
const steps = () => [
    ['.sx-pick', say('프리셋 고르기', 'Pick a preset'), say('프리셋은 봇 설정 한 벌입니다. 마음에 드는 것을 고르고 조금씩 바꾸면 됩니다. 기본 프리셋은 고쳐도 원본이 남습니다.', 'A preset is one full set of bot settings. Pick one you like and change it bit by bit. Bundled presets keep their original.')],
    ['.sain-quick-card .sain-qrow', say('막대로 조절', 'Move a slider'), say('자주 바꾸는 값만 모은 화면입니다. 오른쪽으로 밀수록 봇이 강해지고, 비교 기준에서 달라진 만큼 색으로 보입니다.', 'This page holds the values people change most. Further right means stronger bots, and colour shows how far you are from the preset you compare with.')],
    ['.sx-save', say('저장해야 적용', 'Save to apply'), say('값을 바꾸면 이 자리에 저장 막대가 나옵니다. [저장]을 눌러야 게임에 적용됩니다.', 'This bar appears here once you change something. The game only gets your changes after [Save].')],
    [visible('.sx-burger') ? '.sx-burger' : '.sx-drawer', say('더 자세한 설정', 'Going further'), say('봇별 설정, 전술, 성격은 메뉴에 있습니다. 무엇을 바꿨는지는 ‘바꾼 값’에서 한꺼번에 봅니다.', 'Per-bot settings, tactics and personalities are in the menu. ‘Changed values’ lists everything you changed.')],
    ['.sx-find', say('설정 찾기', 'Find a setting'), say('낱말을 적으면 모든 설정에서 찾아 줍니다. 이 안내는 ? 버튼으로 다시 볼 수 있습니다.', 'Type a word to search every setting. Reopen this guide with the ? button.')],
];
let tour = null;

const visible = selector => [...document.querySelectorAll(selector)].find(e => { const r = e.getBoundingClientRect(); return r.width && r.height; });
const onQuick = () => location.pathname.toLowerCase() === '/sain/presets' && ['', 'quick'].includes(new URLSearchParams(location.search).get('page') ?? '');

/** The first visit: only on the page the guide is about, once its settings are there. */
function welcome() {
    if (read('sain.tour') !== TOUR && onQuick()) openTour();
}

async function openTour() {
    if (closeIntro) closeIntro(true);
    closeTour();
    const mine = tour = { step: 0, focus: document.activeElement };
    if (!onQuick()) window.Blazor?.navigateTo('/sain/presets?page=quick');
    // The preset loads after the page does.
    for (let i = 0; i < 40 && !visible(steps()[1][0]); i++) await new Promise(r => setTimeout(r, 150));
    if (tour !== mine) return;
    if (!onQuick()) { tour = null; return; } // Leaving was refused because of unsaved changes.
    const el = mine.el = document.createElement('div');
    mine.watch = setInterval(() => { if (!onQuick()) closeTour(); }, 300); // A menu click under the guide gives no event to wait for.
    el.id = 'sxTour';
    el.className = 'sx';
    el.innerHTML = '<div class="hole"></div><div class="card" role="dialog" aria-labelledby="sxTourTitle" aria-describedby="sxTourText"></div>';
    document.body.append(el);
    el.addEventListener('click', e => {
        const go = e.target.closest('[data-go]')?.dataset.go;
        if (!go) return;
        if (go === 'x') closeTour(true);
        else showStep(tour.step + Number(go), Number(go));
    });
    showStep(0, 1);
}

/** Skips a step whose part of the page isn't there. */
function showStep(n, way) {
    if (!onQuick()) { closeTour(); return; }
    const all = steps();
    while (all[n] && all[n][0] !== '.sx-save' && !visible(all[n][0])) n += way;
    if (n < 0) return;
    if (!all[n]) { closeTour(true); return; }
    tour.step = n;
    const [selector, title, text] = all[n], last = n === all.length - 1, card = tour.el.querySelector('.card');
    // The save bar only exists while something is unsaved: show a stand-in where it would be.
    tour.el.querySelector('.sx-save')?.remove();
    if (selector === '.sx-save' && !visible(selector)) {
        const bar = document.createElement('div');
        bar.className = 'sx-save';
        bar.setAttribute('aria-hidden', 'true');
        bar.innerHTML = `<div><b>${say('예시: 저장하지 않은 변경 1개', 'Example: 1 unsaved change')}</b></div><span class="sx-btn">${say('모두 되돌리기', 'Undo all')}</span><span class="sx-btn primary">${say('저장', 'Save')}</span>`;
        tour.el.prepend(bar);
    }
    card.innerHTML = `<h3 id="sxTourTitle">${title}</h3><p id="sxTourText">${text}</p><div class="foot"><span class="dots" role="img" aria-label="${n + 1} / ${all.length}">${all.map((_, i) => `<i class="${i === n ? 'on' : ''}"></i>`).join('')}</span>${last ? '' : `<button type="button" class="skip" data-go="x">${say('건너뛰기', 'Skip')}</button>`}${n ? `<button type="button" class="sx-btn" data-go="-1">${say('이전', 'Back')}</button>` : ''}<button type="button" class="sx-btn primary" data-go="${last ? 'x' : '1'}">${last ? say('시작하기', 'Get started') : say('다음', 'Next')}</button></div>`;
    if (selector === '.sx-save') scrollTo({ top: 0, behavior: 'instant' });
    else visible(selector).scrollIntoView({ block: 'center', behavior: 'instant' });
    placeTour();
    card.querySelector('.primary').focus({ preventScroll: true });
}

function placeTour() {
    if (!tour?.el) return;
    const selector = steps()[tour.step][0], hole = tour.el.querySelector('.hole'), card = tour.el.querySelector('.card'), stand = tour.el.querySelector('.sx-save');
    if (stand) {
        const main = document.querySelector('.sx-main'), box = main.getBoundingClientRect(), pad = getComputedStyle(main);
        const left = box.left + parseFloat(pad.paddingLeft), bar = document.querySelector('.sx-bar').getBoundingClientRect();
        Object.assign(stand.style, { left: `${left}px`, top: `${bar.bottom + 12}px`, width: `${box.right - parseFloat(pad.paddingRight) - left}px` });
    }
    const target = stand ?? visible(selector);
    if (!target || !onQuick()) { closeTour(); return; } // The page changed underneath.
    const r = target.getBoundingClientRect(), W = innerWidth, H = innerHeight, w = card.offsetWidth, h = card.offsetHeight, gap = 18;
    const rim = stand ? 0 : 6;
    Object.assign(hole.style, { left: `${r.left - rim}px`, top: `${r.top - rim}px`, width: `${r.width + rim * 2}px`, height: `${r.height + rim * 2}px` });
    const fit = (x, room, size) => Math.max(12, Math.min(x, room - size - 12));
    let x = fit(r.left, W, w), y;
    if (r.bottom + gap + h < H - 8) y = r.bottom + gap;
    else if (r.top - gap - h > 8) y = r.top - gap - h;
    else { y = fit(r.top, H, h); if (r.right + gap + w < W) x = r.right + gap; }
    card.style.left = `${x}px`;
    card.style.top = `${fit(y, H, h)}px`;
}

function closeTour(seen) {
    if (!tour) return;
    const { el, focus, watch } = tour;
    clearInterval(watch);
    tour = null;
    el?.remove();
    if (!seen) return;
    try { localStorage.setItem('sain.tour', TOUR); } catch { }
    if (focus?.isConnected && focus !== document.body) focus.focus({ preventScroll: true });
}

let placing = 0;
const follow = () => {
    if (!tour?.el || placing) return;
    tour.el.classList.add('follow'); // No easing while the page moves, or the frame lags behind.
    placing = requestAnimationFrame(() => { placing = 0; placeTour(); setTimeout(() => tour?.el?.classList.remove('follow'), 150); });
};
addEventListener('scroll', follow, { passive: true, capture: true });
addEventListener('resize', () => { if (tour?.el) showStep(tour.step, 1); });
document.addEventListener('keydown', e => { if (e.key === 'Escape' && tour?.el && !closeIntro) closeTour(true); });

// A ring spreads from where a button was pressed.
document.addEventListener('pointerdown', e => {
    if (!motion || e.button !== 0 || !e.target.closest?.('.sx button:not(:disabled):not(.sx-scrim):not(.sx-away), .sx a.sx-nav, .sx a.sx-btn, .sx-modal button')) return;
    const ring = document.createElement('i');
    ring.className = 'sx-drop';
    ring.style.left = e.clientX + 'px';
    ring.style.top = e.clientY + 'px';
    ring.addEventListener('animationend', () => ring.remove());
    document.body.append(ring);
});
