// SAIN zzap site: language switch, tactic tabs, utility-AI demo, scroll reveal.
(function () {
  "use strict";
  var KEY = "sainzzap.lang";
  var root = document.documentElement;
  var META = {
    ko: {
      title: "SAIN zzap — 문 앞에서 멈추지 않고 고인물처럼 싸우는 봇",
      desc: "SPT 5.0용 SAIN 포크. 문 끼임 수정, 실제 고인물 플레이를 흉내 낸 전술 행동, 바로 쓰는 zzap 프리셋."
    },
    en: {
      title: "SAIN zzap — bots that don't freeze at doors and fight like veterans",
      desc: "A SAIN fork for SPT 5.0: door-stuck fixes, tactics modelled on veteran play, and ready-made zzap presets."
    }
  };

  function store(l) { try { localStorage.setItem(KEY, l); } catch (e) { /* storage blocked */ } }

  function setLang(l, save) {
    if (l !== "ko" && l !== "en") l = "ko";
    root.setAttribute("data-lang", l);
    root.lang = l;
    document.title = META[l].title;
    var d = document.querySelector('meta[name="description"]');
    if (d) d.setAttribute("content", META[l].desc);
    document.querySelectorAll(".lang button").forEach(function (b) {
      b.setAttribute("aria-pressed", String(b.dataset.set === l));
    });
    // a screenshot opens in the language on screen
    document.querySelectorAll("a.screen img[data-ko]").forEach(function (img) { img.parentNode.setAttribute("href", img.getAttribute("data-" + l)); });
    // images that exist in both languages
    document.querySelectorAll("img[data-ko]").forEach(function (img) {
      if (img.dataset.deferred === "1") return; // loaded on demand
      var want = img.dataset[l];
      if (img.getAttribute("src") !== want) img.setAttribute("src", want);
      if (img.dataset["alt" + l]) img.alt = img.dataset["alt" + l];
    });
    document.querySelectorAll("details.fold[open] img[data-deferred]").forEach(function (img) {
      img.setAttribute("src", img.dataset[l]);
    });
    filterFaq();
    if (save) {
      store(l);
      try {
        var u = new URL(location.href);
        u.searchParams.set("lang", l);
        history.replaceState(null, "", u);
      } catch (e) { /* old browser */ }
    }
  }

  // questions: keep the ones that hold every word typed, in the language on screen
  function filterFaq() {
    var box = document.getElementById("faqQ");
    if (!box) return;
    var l = root.lang, words = box.value.trim().toLowerCase().split(" ").filter(Boolean), shown = 0;
    var items = document.querySelectorAll(".faq details");
    box.placeholder = box.getAttribute("data-ph-" + l);
    items.forEach(function (d) {
      var text = "";
      d.querySelectorAll('[lang="' + l + '"]').forEach(function (s) { text += " " + s.textContent.toLowerCase(); });
      var hit = words.every(function (w) { return text.indexOf(w) >= 0; });
      d.hidden = !hit;
      if (hit) shown++;
      if (words.length && hit && shown <= 3) { d.open = true; d.dataset.found = "1"; }
      else if (d.dataset.found) { d.open = false; delete d.dataset.found; }
    });
    document.querySelectorAll(".faq-group").forEach(function (g) { g.hidden = !g.querySelector("details:not([hidden])"); });
    document.getElementById("faqCount").textContent = words.length
      ? (l === "ko" ? items.length + "개 중 " + shown + "개" : shown + " of " + items.length)
      : (l === "ko" ? "질문 " + items.length + "개" : items.length + " questions");
    document.getElementById("faqEmpty").hidden = !(words.length && !shown);
  }
  function openFromHash() {
    var d = location.hash.indexOf("#faq-") === 0 && document.getElementById(location.hash.slice(1));
    if (d) { d.open = true; d.scrollIntoView(); }
  }
  var faqBox = document.getElementById("faqQ");
  if (faqBox) faqBox.addEventListener("input", filterFaq);
  window.addEventListener("hashchange", openFromHash);

  document.querySelectorAll(".lang button").forEach(function (b) {
    b.addEventListener("click", function () { setLang(b.dataset.set, true); });
  });
  setLang(root.getAttribute("data-lang") || "ko", false);
  openFromHash();

  // big GIFs inside <details> load only when opened (saves phone data)
  document.querySelectorAll("details.fold").forEach(function (det) {
    det.addEventListener("toggle", function () {
      if (!det.open) return;
      det.querySelectorAll("img[data-deferred]").forEach(function (img) {
        img.setAttribute("src", img.dataset[root.getAttribute("data-lang")]);
      });
    });
  });

  // tactic tabs
  var tabs = document.querySelectorAll("[role=tab]");
  function pick(tab, focus) {
    tabs.forEach(function (t) {
      var on = t === tab;
      t.setAttribute("aria-selected", String(on));
      t.tabIndex = on ? 0 : -1;
      document.getElementById(t.getAttribute("aria-controls")).hidden = !on;
    });
    if (focus) tab.focus();
  }
  tabs.forEach(function (t, i) {
    t.addEventListener("click", function () { pick(t, false); });
    t.addEventListener("keydown", function (e) {
      var k = e.key, n = null;
      if (k === "ArrowRight") n = tabs[(i + 1) % tabs.length];
      if (k === "ArrowLeft") n = tabs[(i - 1 + tabs.length) % tabs.length];
      if (n) { e.preventDefault(); pick(n, true); }
    });
  });

  // utility-AI demo: scores per scenario, weighted roll like the mod does
  var SCEN = {
    camp: { push: 34, nade: 71, hold: 22, flank: 48, search: 18, retreat: 6,
      ko: "적이 6초 넘게 한자리에 있고 실내 → 수류탄 점수가 오릅니다.",
      en: "The enemy has sat still for 6+ s indoors, so the grenade scores high." },
    reload: { push: 82, nade: 30, hold: 12, flank: 26, search: 20, retreat: 5,
      ko: "장전 소리를 들었고 그 시간 안에 닿을 수 있음 → 밀기 점수가 오릅니다.",
      en: "It heard a reload and can reach the enemy in time, so pushing scores high." },
    hurt: { push: 8, nade: 24, hold: 15, flank: 18, search: 6, retreat: 74,
      ko: "중상이고 상대 수가 많음 → 후퇴. 맞는 중이면 제자리 지키기는 건너뜁니다.",
      en: "Badly hurt and outnumbered, so retreat. While being hit it never just stands still." }
  };
  var ORDER = ["push", "nade", "hold", "flank", "search", "retreat"];
  var demo = document.getElementById("udemo");
  if (demo) {
    var cur = "camp";
    var rows = {};
    ORDER.forEach(function (k) { rows[k] = demo.querySelector('[data-k="' + k + '"]'); });
    var why = demo.querySelector(".why");
    function render(roll) {
      var s = SCEN[cur], total = 0;
      ORDER.forEach(function (k) { total += Math.pow(s[k], 2); });
      var r = Math.random() * total, chosen = ORDER[0];
      for (var i = 0; i < ORDER.length; i++) {
        r -= Math.pow(s[ORDER[i]], 2);
        if (r <= 0) { chosen = ORDER[i]; break; }
      }
      if (!roll) {
        chosen = ORDER.reduce(function (a, b) { return s[a] >= s[b] ? a : b; });
      }
      ORDER.forEach(function (k) {
        rows[k].querySelector(".u-fill").style.width = s[k] + "%";
        rows[k].querySelector(".u-val").textContent = s[k];
        rows[k].classList.toggle("pick", k === chosen);
      });
      why.querySelector('[lang="ko"]').textContent = s.ko;
      why.querySelector('[lang="en"]').textContent = s.en;
    }
    demo.querySelectorAll(".scen button").forEach(function (b) {
      b.addEventListener("click", function () {
        cur = b.dataset.s;
        demo.querySelectorAll(".scen button").forEach(function (x) { x.setAttribute("aria-pressed", String(x === b)); });
        render(false);
      });
    });
    demo.querySelector(".u-btn").addEventListener("click", function () { render(true); });
    render(false);
  }

  // reveal + active nav link
  root.classList.add("js");
  var navLinks = {};
  document.querySelectorAll(".nav a").forEach(function (a) { navLinks[a.getAttribute("href").slice(1)] = a; });
  if ("IntersectionObserver" in window) {
    var io = new IntersectionObserver(function (es) {
      es.forEach(function (e) { if (e.isIntersecting) { e.target.classList.add("in"); io.unobserve(e.target); } });
    }, { rootMargin: "0px 0px -8% 0px" });
    document.querySelectorAll(".rv").forEach(function (el) { io.observe(el); });
    var so = new IntersectionObserver(function (es) {
      es.forEach(function (e) {
        if (!e.isIntersecting) return;
        Object.keys(navLinks).forEach(function (id) { navLinks[id].classList.toggle("on", id === e.target.id); });
      });
    }, { rootMargin: "-45% 0px -50% 0px" });
    document.querySelectorAll("section[id]").forEach(function (s) { so.observe(s); });
  } else {
    document.querySelectorAll(".rv").forEach(function (el) { el.classList.add("in"); });
  }
})();

// ---- The opening scene in the first screen (same scene as the settings page: SAINServerMod/wwwroot/js/sain-ui.js) ----
// Plays once when it comes into view and rests on the name. "Replay with sound" plays it again. Without JS or with reduced motion
// the box just shows the name.
(function () {
"use strict";
const stage = document.getElementById("stage");
if (!stage || !stage.animate) return;
const WIDE = 720; // the scene is drawn at this width and scaled to the box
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


const set = stage.querySelector(".set"), button = document.getElementById("replay"), rest = set.innerHTML;
const fit = () => set.style.setProperty("--s", stage.clientWidth / WIDE);
fit();
if ("ResizeObserver" in window) new ResizeObserver(fit).observe(stage); else addEventListener("resize", fit);
let hush = null;

function play(loud) {
    if (hush) hush();
    hush = null;
    set.innerHTML = `<i class="ground"></i>${'<i class="bot"></i>'.repeat(BOTS)}${'<i class="flash"></i><i class="shot"></i>'.repeat(SHOTS.length)}${rest}<i class="fly"></i>`;
    const find = s => set.querySelector(s), row = find('.row'), mark = find('svg'), word = find('.word'), fly = find('.fly');
    const frame = set.getBoundingClientRect(), scale = frame.width / WIDE;
    const box = e => { const r = e.getBoundingClientRect(); return { left: (r.left - frame.left) / scale, right: (r.right - frame.left) / scale, top: (r.top - frame.top) / scale, bottom: (r.bottom - frame.top) / scale, width: r.width / scale }; };
    const move = (target, frames, delay, duration, easing = 'linear') => target.animate(frames, { delay, duration, easing, fill: 'both' });
    const settle = 'cubic-bezier(.2, .8, .25, 1)';
    const shift = (box(word).right - box(mark).right) / 2, closed = 'inset(-20% 100% -80% 0)', opened = 'inset(-20% 0% -80% 0)';
    const spot = box(find('.dot')), at = [spot.left + shift, spot.top], icon = box(mark), ground = icon.bottom + 84;
    const story = scene(WIDE, ground - at[1] - spot.width);
    const place = (target, size) => Object.assign(target.style, { left: `${at[0] + (spot.width - size) / 2}px`, top: `${at[1] + (spot.width - size) / 2}px`, width: `${size}px`, height: `${size}px` });

    move(row, [{ transform: `translateX(${shift}px)` }, { transform: 'none' }], OPEN, 620, settle);
    move(word, [{ clipPath: closed, transform: 'translateX(-24px)' }, { clipPath: opened, transform: 'none' }], OPEN, 620, settle);
    find('.ground').style.top = `${ground}px`;
    move(find('.ground'), [{ opacity: 0 }, { opacity: 1, offset: .12 }, { opacity: 1, offset: .9 }, { opacity: 0 }], 0, GONE);

    place(fly, spot.width);
    move(fly, story.dot.map(([time, x, y, wide, high, easing]) => ({ offset: time / LAND, easing, transform: `translate(${x.toFixed(1)}px, ${y.toFixed(1)}px) scale(${wide.toFixed(3)}, ${high.toFixed(3)})` })), 0, LAND);
    const inside = story.dot.find(([time, , y]) => time > LEAP && at[1] + y + spot.width / 2 < icon.bottom)[0];
    move(fly, [{ backgroundColor: 'var(--accent)' }, { backgroundColor: 'var(--bg)' }], inside - 20, 40);
    fly.animate([{ opacity: 1 }, { opacity: 0 }], { delay: LAND + 10, duration: 1, fill: 'forwards' });

    const size = spot.width * 1.6, stand = story.lane - (size - spot.width) / 2;
    set.querySelectorAll('.bot').forEach((bot, k) => {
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
    const flashes = set.querySelectorAll('.flash');
    set.querySelectorAll('.shot').forEach((shot, k) => {
        place(shot, spot.width);
        place(flashes[k], size);
        const [time, who] = SHOTS[k], from = [story.bot(who, time), story.lane - 4], aim = story.at(time + 80);
        const over = story.lane - spot.width * (2 + k % 3 * .5), angle = Math.atan2(Math.min(aim[1], over) - from[1], aim[0] - from[0]), reach = Math.hypot(aim[0] - from[0], over - from[1]) + 240;
        const point = d => `translate(${from[0] + Math.cos(angle) * d}px, ${from[1] + Math.sin(angle) * d}px) rotate(${angle}rad)`;
        shot.animate([{ transform: point(size * .7), opacity: 1 }, { transform: point(reach * .75), opacity: 1, offset: .75 }, { transform: point(reach), opacity: 0 }], { delay: time, duration: 260 });
        flashes[k].animate([{ transform: `${point(size * .75)} scale(.5)`, opacity: 1 }, { transform: `${point(size * .85)} scale(1.15)`, opacity: 1, offset: .4 }, { transform: `${point(size * .85)} scale(.7)`, opacity: 0 }], { delay: time, duration: 110 });
    });

    move(find('.tile'), [{ transform: 'scale(.6)', opacity: 0 }, { transform: 'none', opacity: 1 }], 150, 420, settle);
    find('.dot').animate([{ opacity: 0 }, { opacity: 0 }], LAND);
    find('.ring').animate([{ opacity: .9, transform: 'none' }, { opacity: 0, transform: 'scale(2.1)' }], { delay: LAND, duration: 700, easing: 'ease-out' });
    mark.animate([{ transform: 'none' }, { transform: 'translate(-12px, -5px) rotate(-7deg) scale(1.05)', offset: .25 }, { transform: 'translate(4px, 1px) rotate(3deg)', offset: .6 }, { transform: 'none' }], { delay: LAND, duration: 420 });
    if (loud) {
        const stop = sound(story, WIDE);
        const timer = setTimeout(() => { if (hush) hush(); hush = null; }, END);
        hush = () => { clearTimeout(timer); stop(); };
    }
}

button.hidden = false;
button.addEventListener("click", () => play(true));
const calm = window.matchMedia && matchMedia("(prefers-reduced-motion: reduce)").matches;
if (calm) return;
if (!("IntersectionObserver" in window)) { play(false); return; }
const seen = new IntersectionObserver(es => { if (es.some(e => e.isIntersecting)) { seen.disconnect(); play(false); } }, { threshold: .5 });
seen.observe(stage);
})();
