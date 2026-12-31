// Vùng soạn thảo Word. Phần C# (DocxFile) dựng sẵn HTML từ file .docx; ở đây chỉ sửa, rồi trả lại nội dung dạng JSON khi lưu.
// Khối nào không đổi thì trả về { same: mã }, để C# chép nguyên văn đoạn XML gốc.
// Quy ước: mỗi đoạn là một <p>; định dạng riêng nằm trong thuộc tính style, còn định dạng của kiểu (Heading 1…) nằm trong CSS theo data-style.
(() => {
'use strict';

const $ = id => document.getElementById(id);
const root = $('doc'), stage = $('stage'), sheets = $('sheets'), wrap = $('wrap'), pick = $('pick'), menu = $('menu'), finder = $('find');
const post = message => window.chrome?.webview?.postMessage(message);
const PX = 96 / 72, GAP = 16, ZW = '\u200B';

let setup = { cols: 1, border: '', color: '', head: '', headAlign: 'center', foot: '', footAlign: 'center', mark: '', first: false }, base = {};
let page = setup.page = { w: 595.3, h: 841.9, top: 72, right: 72, bottom: 72, left: 72 };
let nums = {}, styles = {}, plain = 'Normal', media = {}, urls = {};
let baseline = new Map();
let zoom = 1, session = '', serial = 0, composing = false, picked = null;

// ---- Đọc định dạng ----

const pt = value => {
    const n = parseFloat(value);
    return Number.isNaN(n) ? null : Math.round((value.endsWith('px') ? n / PX : n) * 20) / 20;
};
const hex = value => {
    const m = /^rgba?\((\d+), (\d+), (\d+)(?:, ([\d.]+))?\)$/.exec(value);
    if (m) return m[4] === '0' ? '' : [m[1], m[2], m[3]].map(v => (+v).toString(16).padStart(2, '0')).join('').toUpperCase();
    return /^#[0-9a-f]{6}$/i.test(value) ? value.slice(1).toUpperCase() : '';
};
const fontOf = value => value.split(',')[0].trim().replace(/^["']|["']$/g, '');

/** Định dạng ghi thẳng trên phần tử, cộng thêm vào định dạng của phần tử bao ngoài. */
function look(el, up) {
    const s = el.style, o = { ...up };
    if (el.dataset.r !== undefined) o.r = el.dataset.r;
    if (el.dataset.h !== undefined) o.l = el.dataset.h;
    if (el.dataset.u !== undefined) o.l = 'url:' + el.dataset.u;
    if (s.fontWeight) o.b = s.fontWeight === 'bold' || +s.fontWeight >= 600;
    if (s.fontStyle) o.i = s.fontStyle === 'italic';
    if (s.textDecorationLine) {
        o.u = s.textDecorationLine.includes('underline');
        o.s = s.textDecorationLine.includes('line-through');
    }
    if (s.fontFamily) o.f = fontOf(s.fontFamily);
    if (s.fontSize) o.z = Math.round(pt(s.fontSize) * 2) / 2;
    if (s.color) o.c = hex(s.color);
    if (s.backgroundColor) o.h = hex(s.backgroundColor);
    if (s.verticalAlign) o.v = s.verticalAlign === 'super' || s.verticalAlign === 'sub' ? s.verticalAlign : '';
    if (s.textTransform) o.cp = s.textTransform === 'uppercase';
    if (s.fontVariantCaps) o.sc = s.fontVariantCaps === 'small-caps';
    if (s.textDecorationStyle) o.us = s.textDecorationStyle === 'solid' ? '' : s.textDecorationStyle;
    if (s.letterSpacing) o.sp = s.letterSpacing === 'normal' ? 0 : pt(s.letterSpacing);
    return o;
}

// ---- Nội dung thành JSON ----

const isLocked = n => n.nodeType === 1 && (n.classList.contains('k') || n.classList.contains('z'));

function para(p) {
    const s = p.style, d = p.dataset, items = [];
    const o = {
        t: 'p', id: d.id || '', base: d.id || d.base || '', st: d.style || '', al: s.textAlign, li: d.line || '',
        be: pt(s.marginTop), af: pt(s.marginBottom), le: pt(s.marginLeft), ri: pt(s.marginRight), fi: pt(s.textIndent),
        num: d.num || '', lv: +d.lvl || 0, sect: 'sect' in d, c: items,
        bd: d.bd, sh: d.sh, fl: d.fl, dc: d.drop, // chỉ có khi đã đổi ở đây
    };
    let empty = null, endsWithBreak = false;
    const add = (text, fmt) => {
        const last = items.at(-1);
        if (last?.t === 'r' && JSON.stringify(last.p) === JSON.stringify(fmt)) last.x += text;
        else items.push({ t: 'r', x: text, p: fmt });
    };
    (function walk(node, fmt) {
        for (const n of node.childNodes) {
            if (n.nodeType === 3) {
                const text = n.data.replaceAll(ZW, '');
                empty ??= fmt;
                if (text) { add(text, fmt); endsWithBreak = text.endsWith('\n'); }
            } else if (n.nodeType !== 1) {
                continue;
            } else if (n.nodeName === 'BR') {
                empty ??= fmt;
                add('\n', fmt);
                endsWithBreak = true;
            } else if (n.nodeName === 'IMG') {
                items.push({ t: 'i', k: n.dataset.k || '', n: n.dataset.n || '', w: pt(n.style.width) || 0, h: pt(n.style.height) || 0, l: fmt.l, d: n.dataset.k ? undefined : n.dataset.make, a: n.alt || undefined });
                endsWithBreak = false;
            } else if (n.dataset.cm && !n.dataset.k) {
                items.push({ t: n.classList.contains('cs') ? 'cs' : 'ce', c: n.dataset.cm });
            } else if (n.classList.contains('fn') && !n.dataset.k) {
                items.push({ t: 'fn', x: n.dataset.f });
                endsWithBreak = false;
            } else if (n.classList.contains('eq') && !n.dataset.k) {
                items.push({ t: 'eq', x: mathWord(parseMath(n.dataset.q)), k: n.dataset.was });
                endsWithBreak = false;
            } else if (n.dataset.gone) {
                items.push({ t: 'gone', k: n.dataset.gone });
            } else if (n.dataset.bm && !n.dataset.k) {
                items.push({ t: 'bm', x: n.dataset.bm });
            } else if (isLocked(n)) {
                items.push({ t: 'k', k: n.dataset.k, l: fmt.l });
                if (n.classList.contains('k')) endsWithBreak = false;
            } else if (n.classList.contains('pb')) {
                items.push({ t: 'pb' });
                endsWithBreak = false;
            } else {
                walk(n, look(n, fmt));
            }
        }
    })(p, {});
    if (endsWithBreak) { // <br> cuối đoạn chỉ để giữ chỗ cho con trỏ
        const last = items.findLast(i => i.t === 'r');
        last.x = last.x.slice(0, -1);
        if (!last.x) items.splice(items.indexOf(last), 1);
    }
    if (!items.some(i => !['k', 'cs', 'ce', 'fn', 'eq', 'bm', 'gone'].includes(i.t))) items.push({ t: 'r', x: '', p: empty || {} });
    return o;
}

const cellsOf = tr => [...tr.cells].filter(c => !c.classList.contains('g'));
const rowsOf = table => [...table.tBodies[0].rows];
const idOf = el => ({ id: el.dataset.id || '', base: el.dataset.id || el.dataset.base || '' });

/** @param inner cách ghi các khối nằm trong ô */
function block(el, inner = block) {
    if (el.nodeName === 'P') return para(el);
    if ('toc' in el.dataset) return { t: 'toc', items: [...el.querySelectorAll('p[data-at]')].map(p => ({ x: p.children[0].textContent, n: p.children[2].textContent, lv: +p.dataset.level })) };
    if (el.nodeName !== 'TABLE') return { t: 'keep', id: el.dataset.id };
    return {
        t: 'tbl', ...idOf(el), al: el.dataset.al, gw: 'gw' in el.dataset || undefined,
        grid: [...el.querySelectorAll(':scope > colgroup > col')].map(c => pt(c.style.width) || 0),
        rows: rowsOf(el).map(tr => ({
            ...idOf(tr), head: tr.dataset.head, rh: tr.dataset.rh,
            c: cellsOf(tr).map(td => ({ ...idOf(td), span: +td.dataset.span || 1, vm: td.dataset.vm || '', fill: td.dataset.fill, bd: td.dataset.bd, va: td.dataset.va, c: blocksIn(td).map(b => inner(b)) })),
        })),
    };
}

const blocksIn = el => [...el.children].filter(c => c.nodeName === 'P' || c.nodeName === 'TABLE' || c.classList.contains('kb'));

function changed(el) {
    const id = el.dataset.id;
    return id && baseline.get(id) === JSON.stringify(block(el)) ? { same: id } : block(el, changed);
}

function remember() {
    baseline = new Map();
    for (const el of root.querySelectorAll('p[data-id], table[data-id], .kb[data-id]')) {
        if (!el.parentElement.closest('.kb')) baseline.set(el.dataset.id, JSON.stringify(block(el)));
    }
}

/** @param quiet bản sao lưu chạy ngầm: không cắt ngang bước đang gõ */
function save(quiet) {
    if (quiet && composing) return null;
    if (!quiet || history[at]?.kind !== 'type') commit('save');
    const used = {}, shown = new Set([...root.querySelectorAll('.z[data-cm]')].map(m => m.dataset.cm)), lists = {};
    root.querySelectorAll('img[data-n]').forEach(i => used[i.dataset.n] = media[i.dataset.n]);
    root.querySelectorAll('p[data-num^="new:"]').forEach(p => lists[p.dataset.num] = nums[p.dataset.num].lv);
    if (!quiet) history[at].closed = true;
    const changes = Object.fromEntries(Object.entries(setup).filter(([k, v]) => k !== 'rich' && JSON.stringify(v) !== JSON.stringify(base[k])));
    return {
        blocks: blocksIn(root).map(changed), media: used, version: history[at].version, lists,
        setup: Object.keys(changes).length ? changes : null,
        comments: Object.fromEntries([...shown].filter(id => comments[id] && (!known.includes(id) || comments[id].edited)).map(id => [id, comments[id]])),
        gone: known.filter(id => !shown.has(id)),
    };
}

// ---- Lần theo thay đổi, hoàn tác ----

const cache = new WeakMap();
const observer = new MutationObserver(records => stale(records));
let history = [], at = -1, version = 0, savedVersion = 0;

function stale(records) {
    for (const r of records) {
        let n = r.target;
        while (n && n.parentNode !== root) n = n.parentNode;
        if (n) cache.delete(n);
    }
}

function htmlOf(el) {
    let html = cache.get(el);
    if (html === undefined) cache.set(el, html = el.outerHTML);
    return html;
}

function pathOf(node, offset) {
    const path = [offset];
    for (let n = node; n !== root; n = n.parentNode) {
        if (!n?.parentNode) return null;
        path.unshift([...n.parentNode.childNodes].indexOf(n));
    }
    return path;
}

function follow(path) {
    let n = root;
    for (const i of path.slice(0, -1)) n = n.childNodes[Math.min(i, n.childNodes.length - 1)] ?? n;
    return [n, Math.min(path.at(-1), n.nodeType === 3 ? n.length : n.childNodes.length)];
}

function selectionPath() {
    const r = range();
    const a = r && pathOf(r.startContainer, r.startOffset), b = r && pathOf(r.endContainer, r.endOffset);
    return a && b ? [a, b] : null;
}

/** Ghi lại một bước để hoàn tác. Gõ liền tay thì gộp thành một bước. */
function commit(kind) {
    tidy(root);
    renumber();
    joinBorders();
    stale(observer.takeRecords());
    const html = [...root.children].map(htmlOf), last = history[at], now = Date.now(), doc = JSON.stringify(setup) + notes;
    if (last && last.html.length === html.length && last.html.every((h, i) => h === html[i]) && last.full === doc) {
        last.selection = selectionPath() ?? last.selection;
        return;
    }
    const step = { html, selection: selectionPath(), kind, time: now, version: ++version, closed: false, full: doc, doc: JSON.stringify(setup), notes };
    if (kind === 'type' && last?.kind === 'type' && !last.closed && now - last.time < 1000) {
        history[at] = step;
        history.length = at + 1;
    } else {
        history.length = at + 1;
        history.push(step);
        if (history.length > 200) history.shift();
        at = history.length - 1;
    }
    after();
}

function travel(by) {
    commit('type');
    const next = history[at + by];
    if (!next) return;
    const old = [...root.children], oldHtml = old.map(htmlOf);
    let head = 0, tail = 0;
    while (head < oldHtml.length && head < next.html.length && oldHtml[head] === next.html[head]) head++;
    while (tail < oldHtml.length - head && tail < next.html.length - head && oldHtml.at(-1 - tail) === next.html.at(-1 - tail)) tail++;
    const t = document.createElement('template');
    t.innerHTML = next.html.slice(head, next.html.length - tail).join('');
    const before = old[old.length - tail] ?? null;
    old.slice(head, old.length - tail).forEach(n => n.remove());
    root.insertBefore(t.content, before);
    at += by;
    next.closed = true;
    if (next.doc !== JSON.stringify(setup)) { setup = JSON.parse(next.doc); useSetup(); }
    if (next.notes !== notes) comments = JSON.parse(notes = next.notes);
    renumber();
    if (next.selection) {
        const [a, b] = next.selection.map(follow);
        select(a[0], a[1], b[0], b[1]);
        reveal();
    }
    after();
    showTalk();
}

/** Trình duyệt đôi khi để chữ nằm ngoài đoạn, hoặc để trang trống trơn. */
function tidy(el) {
    let p = null;
    for (const n of [...el.childNodes]) {
        if (n.nodeType === 1 && (n.nodeName === 'P' || n.nodeName === 'TABLE' || n.classList.contains('kb'))) {
            p = null;
            continue;
        }
        if (n.nodeType === 8 || (n.nodeType === 3 && !n.data.trim())) { n.remove(); continue; }
        if (!p) n.before(p = newPara());
        if (n.nodeName === 'DIV') { p.append(...n.childNodes); n.remove(); p = null; } else p.append(n);
    }
    if (el.lastElementChild?.nodeName !== 'P') el.append(newPara());
    for (const e of el === root ? root.querySelectorAll('p:empty, td:empty') : []) e.append(e.nodeName === 'P' ? document.createElement('br') : newPara());
}

// ---- Vùng chọn ----

let lastRange = null;

function range() {
    const s = getSelection();
    if (s.rangeCount && root.contains(s.getRangeAt(0).commonAncestorContainer)) return s.getRangeAt(0);
    return lastRange && root.contains(lastRange.commonAncestorContainer) ? lastRange : null;
}

function select(a, ao, b = a, bo = ao) {
    const r = document.createRange();
    r.setStart(a, ao);
    r.setEnd(b, bo);
    const s = getSelection();
    s.removeAllRanges();
    s.addRange(r);
    lastRange = r.cloneRange();
}

function caretAt(el, end = false) {
    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    let n = null;
    while (walker.nextNode()) {
        if (walker.currentNode.parentElement.closest('.k')) continue;
        n = walker.currentNode;
        if (!end) break;
    }
    if (n) return select(n, end ? n.length : 0);
    const br = el.querySelector('br');
    br ? select(br.parentNode, [...br.parentNode.childNodes].indexOf(br)) : select(el, end ? el.childNodes.length : 0);
}

const up = (node, test) => {
    for (let n = node; n && n !== root; n = n.parentNode) if (n.nodeType === 1 && test(n)) return n;
    return null;
};
const paraOf = node => up(node, n => n.nodeName === 'P' && !n.closest('.kb'));
const cellOf = node => up(node, n => n.nodeName === 'TD' && !n.closest('.kb'));

/** Con trỏ luôn phải nằm trong một đoạn thì các lệnh mới có chỗ làm. */
function ready() {
    let r = range();
    if (!r || !(paraOf(r.startContainer) || !r.collapsed)) {
        const p = [...root.children].findLast(e => e.nodeName === 'P') ?? root.appendChild(newPara());
        caretAt(p, true);
        r = range();
    }
    return r;
}

function parasIn(r) {
    const found = [...root.querySelectorAll('p')].filter(p => !p.closest('.kb') && r.intersectsNode(p));
    if (found.length > 1 && !r.collapsed) { // kéo chọn tới đầu dòng dưới thì dòng dưới chưa tính
        const end = document.createRange();
        end.setStart(found.at(-1), 0);
        end.setEnd(r.endContainer, r.endOffset);
        if (!end.toString() && !end.cloneContents().querySelector('img, .k')) found.pop();
    }
    return found;
}

function reveal() {
    const r = range();
    if (!r) return;
    let box = r.getClientRects()[0] ?? (r.startContainer.nodeType === 1 ? r.startContainer : r.startContainer.parentElement).getBoundingClientRect();
    if (box.top < 40) scrollBy(0, box.top - 120);
    else if (box.bottom > innerHeight - 30) scrollBy(0, box.bottom - innerHeight + 120);
}

// ---- Định dạng chữ ----

function textsIn(r) {
    if (r.collapsed) return [];
    let { startContainer: sc, startOffset: so, endContainer: ec, endOffset: eo } = r;
    if (ec.nodeType === 3 && eo > 0 && eo < ec.length) ec.splitText(eo);
    if (sc.nodeType === 3 && so > 0 && so < sc.length) {
        const n = sc.splitText(so);
        if (ec === sc) { ec = n; eo -= so; }
        [sc, so] = [n, 0];
    }
    const whole = document.createRange();
    whole.setStart(sc, so);
    whole.setEnd(ec, eo);
    const top = whole.commonAncestorContainer;
    const all = [], one = document.createRange();
    const walker = document.createTreeWalker(top.nodeType === 3 ? top.parentNode : top, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
        const n = walker.currentNode;
        if (!n.length || !paraOf(n) || n.parentElement.closest('.k')) continue;
        one.selectNodeContents(n);
        if (whole.compareBoundaryPoints(Range.START_TO_START, one) <= 0 && whole.compareBoundaryPoints(Range.END_TO_END, one) >= 0) all.push(n);
    }
    return all;
}

const isInline = n => n.nodeType === 1 && n.nodeName === 'SPAN';

/** Tách các thẻ bao ngoài để thẻ trong cùng chỉ còn chứa đúng nút này. */
function isolate(n) {
    let inner = null, c = n;
    while (isInline(c.parentNode)) {
        const parent = c.parentNode;
        if (c.previousSibling) {
            const a = parent.cloneNode(false);
            while (parent.firstChild !== c) a.append(parent.firstChild);
            parent.before(a);
        }
        if (c.nextSibling) {
            const b = parent.cloneNode(false);
            while (c.nextSibling) b.append(c.nextSibling);
            parent.after(b);
        }
        inner ??= parent;
        c = parent;
    }
    if (!inner) {
        inner = document.createElement('span');
        n.before(inner);
        inner.append(n);
    }
    return inner;
}

function chain(el) {
    const all = [];
    for (let e = el; isInline(e); e = e.parentNode) all.push(e);
    return all;
}

function put(inner, name, value) {
    for (const e of chain(inner)) e.style.removeProperty(name);
    if (value) inner.style.setProperty(name, value);
}

/** Định dạng nhìn thấy, tính cả kiểu của đoạn. */
function seen(node) {
    const el = node.nodeType === 1 ? node : node.parentElement, s = getComputedStyle(el);
    let line = '', back = '', raise = '', under = '';
    for (let e = el; e && e !== root; e = e.parentElement) {
        const c = getComputedStyle(e);
        line += c.textDecorationLine;
        if (c.textDecorationLine.includes('underline') && c.textDecorationStyle !== 'solid') under ||= c.textDecorationStyle;
        back ||= hex(c.backgroundColor);
        if (e.nodeName === 'P') break;
        if (isInline(e) && /^su/.test(c.verticalAlign)) raise ||= c.verticalAlign;
    }
    return {
        b: +s.fontWeight >= 600, i: s.fontStyle === 'italic', cp: s.textTransform === 'uppercase', sc: s.fontVariantCaps === 'small-caps', us: under, u: line.includes('underline'), s: line.includes('line-through'),
        f: fontOf(s.fontFamily), z: Math.round(parseFloat(s.fontSize) / PX * 2) / 2, c: hex(s.color), h: back, v: raise,
    };
}

function applyTo(inner, key, value) {
    const now = seen(inner);
    switch (key) {
        case 'b': put(inner, 'font-weight', value ? 'bold' : 'normal'); break;
        case 'i': put(inner, 'font-style', value ? 'italic' : 'normal'); break;
        case 'u': case 's': {
            now[key] = value;
            put(inner, 'text-decoration-line', [now.u && 'underline', now.s && 'line-through'].filter(Boolean).join(' ') || 'none');
            break;
        }
        case 'f': put(inner, 'font-family', JSON.stringify(value)); break;
        case 'z': put(inner, 'font-size', value + 'pt'); break;
        case 'step': put(inner, 'font-size', step(now.z, value) + 'pt'); break;
        case 'c': put(inner, 'color', value ? '#' + value : ''); break;
        case 'h':
            put(inner, 'background-image', '');
            put(inner, 'background-color', value ? '#' + value : '');
            break;
        case 'v': put(inner, 'vertical-align', now.v === value ? '' : value); break;
        case 'cp': put(inner, 'text-transform', value ? 'uppercase' : 'none'); break;
        case 'sc': put(inner, 'font-variant-caps', value ? 'small-caps' : 'normal'); break;
        case 'us':
            now.u = value !== null;
            put(inner, 'text-decoration-line', [now.u && 'underline', now.s && 'line-through'].filter(Boolean).join(' ') || 'none');
            put(inner, 'text-decoration-style', value || 'solid');
            break;
        case 'sp': put(inner, 'letter-spacing', value ? value + 'pt' : 'normal'); break;
        case 'paint':
            for (const k of ['b', 'i', 'u', 's', 'f', 'z', 'h', 'c', 'cp', 'sc']) if (now[k] !== value[k]) applyTo(inner, k, value[k]);
            if (value.us && value.u) applyTo(inner, 'us', value.us);
            if (now.v !== value.v) put(inner, 'vertical-align', value.v || 'baseline');
            break;
        case 'clear':
            for (const e of chain(inner)) e.removeAttribute('style');
            break;
    }
}

const SIZES = [8, 9, 10, 10.5, 11, 12, 13, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];
const step = (size, by) => by > 0 ? SIZES.find(s => s > size) ?? Math.min(size + 12, 400) : SIZES.findLast(s => s < size) ?? Math.max(size - 1, 1);

function format(key, value) {
    const r = ready();
    if (r.collapsed) {
        const mark = document.createTextNode(ZW);
        const br = r.startContainer.nodeType === 1 ? r.startContainer.childNodes[r.startOffset] : null;
        r.insertNode(mark);
        if (br?.nodeName === 'BR') br.remove();
        const inner = isolate(mark);
        applyTo(inner, key, typeof value === 'function' ? value([mark]) : value);
        select(mark, 1);
    } else {
        const nodes = textsIn(r);
        const blanks = parasIn(range()).filter(p => !p.textContent.replaceAll(ZW, '') && !p.querySelector('img'));
        const to = typeof value === 'function' ? value(nodes) : value;
        nodes.forEach(n => applyTo(isolate(n), key, to));
        for (const p of blanks) {
            const br = p.querySelector('br') ?? p.appendChild(document.createElement('br'));
            applyTo(isolate(br), key, to);
        }
        if (nodes.length) {
            new Set(nodes.map(n => n.parentElement.closest('p'))).forEach(join);
            select(nodes[0], 0, nodes.at(-1), nodes.at(-1).length);
        }
    }
    commit('format');
}

/** Gộp các mảnh chữ đứng cạnh nhau có cùng định dạng. */
function join(p) {
    for (const s of [...p.querySelectorAll('span')]) {
        const prev = s.previousSibling;
        if (s.isConnected && isInline(s) && prev && isInline(prev) && !s.className && !prev.className && s.cloneNode(false).isEqualNode(prev.cloneNode(false))) {
            prev.append(...s.childNodes);
            s.remove();
        }
    }
}

const toggle = key => format(key, nodes => nodes.length ? !nodes.every(n => seen(n)[key]) : true);

// ---- Đoạn văn ----

function newPara(like) {
    const p = document.createElement('p');
    p.dataset.style = like?.dataset.style ?? plain;
    p.append(document.createElement('br'));
    return p;
}

const isBlank = p => !p.textContent.replaceAll(ZW, '') && !p.querySelector('img, .k, .pb');

function paragraphs(change, kind = 'format') {
    const r = ready(), path = selectionPath();
    parasIn(r).forEach(change);
    if (path && !getSelection().rangeCount) select(...follow(path[0]), ...follow(path[1]));
    commit(kind);
}

function setLine(p, code) {
    p.dataset.line = code;
    const value = +code.slice(1);
    if (code[0] === 'a') {
        p.style.setProperty('--k', value / 240);
        p.style.lineHeight = 'calc(var(--k) * var(--f))';
    } else {
        p.style.lineHeight = code[0] === 'e' ? value / 20 + 'pt' : `max(${value / 20}pt, 1.17em)`;
    }
}

function setStyle(p, id) {
    const old = styles[p.dataset.style], next = styles[id];
    p.dataset.style = id;
    delete p.dataset.line;
    for (const name of ['text-align', 'line-height', '--k', 'margin-top', 'margin-bottom', 'margin-left', 'margin-right', 'text-indent']) p.style.removeProperty(name);
    if (next?.num) {
        p.dataset.num = next.num;
        p.dataset.lvl = next.lvl || 0;
    } else if (old?.num && old.num === p.dataset.num) {
        delete p.dataset.num;
        delete p.dataset.lvl;
    }
    // Cả đoạn cùng một phông, cỡ, màu đặt riêng thì nhường cho kiểu mới; vài chữ đậm trong câu thì giữ.
    const texts = [];
    const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) if (walker.currentNode.length && !walker.currentNode.parentElement.closest('.k')) texts.push(walker.currentNode);
    if (!texts.length) texts.push(...p.querySelectorAll('br'));
    for (const name of ['font-family', 'font-size', 'color', 'font-weight', 'font-style']) {
        const spans = texts.map(t => chain(t.parentElement));
        if (spans.length && spans.every(c => c.some(e => e.style.getPropertyValue(name)))) spans.flat().forEach(e => e.style.removeProperty(name));
    }
}

// ---- Danh sách ----

const LEVELS = {
    bullet: ['•', 'o', '▪'].map(text => ({ fmt: 'bullet', text })),
    number: ['decimal', 'lowerLetter', 'lowerRoman'].map(fmt => ({ fmt })),
};

function newList(kind) {
    const id = `new:${kind}:${++serial}`;
    nums[id] = {
        abs: id,
        lv: Array.from({ length: 9 }, (_, l) => ({ ...LEVELS[kind][l % 3], text: LEVELS[kind][l % 3].text ?? `%${l + 1}.`, start: 1, left: 36 * (l + 1), hang: 18 })),
    };
    return id;
}

const levelOf = p => p.dataset.num ? nums[p.dataset.num]?.lv[+p.dataset.lvl || 0] : null;
const kindOf = p => { const l = levelOf(p); return l ? l.fmt === 'bullet' ? 'bullet' : 'number' : ''; };

function dropList(p) {
    delete p.dataset.num;
    delete p.dataset.lvl;
    p.style.removeProperty('margin-left');
    p.style.removeProperty('text-indent');
}

function list(kind) {
    const all = parasIn(ready()), on = !all.every(p => kindOf(p) === kind);
    const prev = all[0]?.previousElementSibling;
    const id = on && (prev?.nodeName === 'P' && kindOf(prev) === kind ? prev.dataset.num : newList(kind));
    paragraphs(p => {
        const level = p.dataset.lvl || 0;
        dropList(p);
        if (on) [p.dataset.num, p.dataset.lvl] = [id, level];
    });
}

function indent(by) {
    paragraphs(p => {
        if (p.dataset.num) p.dataset.lvl = Math.min(8, Math.max(0, (+p.dataset.lvl || 0) + by));
        else p.style.marginLeft = Math.max(0, (pt(getComputedStyle(p).marginLeft) || 0) + by * 36) + 'pt';
    });
}

function count(n, fmt) {
    if (fmt === 'lowerLetter' || fmt === 'upperLetter') {
        const s = String.fromCharCode(97 + (n - 1) % 26).repeat(Math.floor((n - 1) / 26) + 1);
        return fmt === 'lowerLetter' ? s : s.toUpperCase();
    }
    if (fmt === 'lowerRoman' || fmt === 'upperRoman') {
        let s = '';
        for (const [v, r] of [[1000, 'm'], [900, 'cm'], [500, 'd'], [400, 'cd'], [100, 'c'], [90, 'xc'], [50, 'l'], [40, 'xl'], [10, 'x'], [9, 'ix'], [5, 'v'], [4, 'iv'], [1, 'i']]) while (n >= v) { s += r; n -= v; }
        return fmt === 'lowerRoman' ? s : s.toUpperCase();
    }
    return fmt === 'none' ? '' : fmt === 'decimalZero' ? String(n).padStart(2, '0') : String(n);
}

function renumber() {
    root.querySelectorAll('.fn').forEach((f, i) => { if (f.textContent !== String(i + 1)) f.textContent = i + 1; });
    const counters = {}, started = new Set();
    const set = (p, name, value) => { if (p.style.getPropertyValue(name) !== value) p.style.setProperty(name, value); };
    for (const p of root.querySelectorAll('p[data-num], p[data-marker]')) {
        const def = nums[p.dataset.num], l = +p.dataset.lvl || 0, level = def?.lv[l];
        if (!level) {
            if (p.dataset.marker !== undefined) delete p.dataset.marker;
            continue;
        }
        const c = counters[def.abs] ??= [];
        if (!started.has(p.dataset.num)) {
            started.add(p.dataset.num);
            def.lv.forEach((v, i) => { if (v.over) c[i] = undefined; });
        }
        c[l] = c[l] === undefined ? level.start : c[l] + 1;
        c.length = l + 1;
        const text = level.fmt === 'bullet' ? level.text : level.text.replace(/%(\d)/g, (_, d) => count(c[d - 1] ?? def.lv[d - 1]?.start ?? 1, def.lv[d - 1]?.fmt));
        const marker = text + ' ';
        if (p.dataset.marker !== marker) p.dataset.marker = marker;
        const own = pt(p.style.textIndent);
        set(p, '--ml', level.left + 'pt');
        set(p, '--hang', (own !== null ? Math.max(0, -own) : level.hang) + 'pt');
    }
}

// ---- Gõ phím ----

function clearCells(r) {
    const a = cellOf(r.startContainer), b = cellOf(r.endContainer);
    if (r.collapsed || a === b || !(a || b)) return false;
    const table = (a ?? b).closest('table');
    if (!(a && b && a.closest('table') === b.closest('table'))) return false;
    const cells = [...table.querySelectorAll('td')].filter(c => r.intersectsNode(c) && c.closest('table') === table);
    for (const c of cells) {
        const first = c.querySelector('p') ?? newPara();
        c.replaceChildren(first);
        const all = document.createRange();
        all.selectNodeContents(first);
        cut(all);
        if (isBlank(first)) hold(first);
    }
    caretAt(cells[0]);
    return true;
}

function erase() {
    const r = range();
    if (r && !r.collapsed) wipe(r);
}

/** Xoá phần nằm gọn trong một đoạn, để lại một dấu mang định dạng của chữ đầu tiên bị xoá. */
function cut(part) {
    const mark = document.createTextNode(ZW), first = textsIn(part)[0];
    if (first) first.before(mark);
    else part.insertNode(mark);
    part.setStartAfter(mark);
    part.deleteContents();
    return mark;
}

/** Xoá vùng chọn. Để trình duyệt làm thì nó ghi định dạng của kiểu vào từng chữ và mất mã của mảnh chữ gốc. */
function wipe(r) {
    const only = paraOf(r.startContainer);
    if (only && only === paraOf(r.endContainer)) {
        select(cut(r.cloneRange()), 1);
        return;
    }
    if (clearCells(r)) return;
    let box = r.commonAncestorContainer;
    while (box !== root && box.nodeName !== 'TD') box = box.parentNode;
    const from = [r.startContainer, r.startOffset], to = [r.endContainer, r.endOffset];
    const blocks = blocksIn(box).filter(b => r.intersectsNode(b)), first = blocks[0], last = blocks.at(-1);
    const cutIn = p => {
        const part = document.createRange();
        part.selectNodeContents(p);
        if (p.contains(from[0])) part.setStart(...from);
        if (p.contains(to[0])) part.setEnd(...to);
        cut(part);
    };
    const spot = first?.previousElementSibling ?? null, whole = document.createRange();
    whole.setStart(...from);
    whole.setEnd(...to);
    for (const b of blocks) {
        const one = document.createRange();
        one.selectNode(b);
        const isWhole = whole.compareBoundaryPoints(Range.START_TO_START, one) <= 0 && whole.compareBoundaryPoints(Range.END_TO_END, one) >= 0;
        if (b.nodeName === 'P' && (b === first || b === last)) cutIn(b);
        else if (b.nodeName === 'TABLE' && !isWhole) b.querySelectorAll('p').forEach(p => { if (!p.closest('.kb') && whole.intersectsNode(p)) cutIn(p); });
        else b.remove();
    }
    for (const p of box.querySelectorAll('p')) if (isBlank(p) && !p.querySelector('br')) hold(p);
    tidy(box);
    if (first !== last && first?.nodeName === 'P' && last.nodeName === 'P') merge(first, last);
    else if (first?.isConnected) caretAt(first.nodeName === 'P' ? first : [...first.querySelectorAll('p')].find(isBlank) ?? first, true);
    else caretAt(spot?.nextElementSibling ?? spot ?? box.firstElementChild);
}

const lastRun = p => [...p.querySelectorAll('span:not(.z):not(.k):not(.pb)')].findLast(s => !s.closest('.k'));

/** Đoạn trống vẫn nhớ phông, cỡ của chữ từng nằm trong nó. */
function hold(p, run = lastRun(p)) {
    const deep = run ?? p;
    p.querySelectorAll('br').forEach(b => b.remove());
    deep.append(document.createElement('br'));
}

/** Nối đoạn b vào cuối đoạn a. */
function merge(a, b) {
    if (isBlank(a) && !('sect' in a.dataset)) {
        b.prepend(...a.querySelectorAll('.z'));
        a.remove();
        return caretAt(b);
    }
    const tail = a.querySelectorAll('br');
    if (tail.length && isAfterAll(tail[tail.length - 1], a)) tail[tail.length - 1].remove();
    const mark = document.createTextNode(ZW), run = lastRun(a);
    run && !run.nextSibling && isAfterAll(run, a) ? run.append(mark) : a.append(mark);
    if (!isBlank(b)) a.append(...b.childNodes);
    if ('sect' in b.dataset) a.dataset.sect = '';
    b.remove();
    select(mark, 1);
}

function isAfterAll(node, p) {
    for (let n = node; n !== p; n = n.parentNode) if (n.nextSibling) return false;
    return true;
}

/** Tách đoạn ở con trỏ; trả về hai nửa. */
function split() {
    erase();
    const r = ready(), p = paraOf(r.startContainer);
    const tail = document.createRange();
    tail.setStart(r.startContainer, r.startOffset);
    tail.setEnd(p, p.childNodes.length);
    const rest = tail.extractContents(), next = p.cloneNode(false);
    if (p.dataset.id) next.dataset.base = p.dataset.id;
    delete next.dataset.id;
    delete p.dataset.sect; // dấu ngắt phần đi theo nửa sau, như Word
    next.append(rest);
    p.after(next);
    if (isBlank(p)) hold(p);
    if (isBlank(next)) hold(next, next.querySelector('span:not(.z)') ?? next);
    return [p, next];
}

function enter() {
    const r = ready(), p = paraOf(r.startContainer);
    if (r.collapsed && p.dataset.num && isBlank(p)) {
        dropList(p);
        return commit('enter');
    }
    const [, next] = split();
    if (isBlank(next) && styles[next.dataset.style]?.next) setStyle(next, styles[next.dataset.style].next);
    caretAt(next);
    reveal();
    commit('enter');
}

function isAtEdge(r, p, end) {
    const t = document.createRange();
    end ? (t.setStart(r.endContainer, r.endOffset), t.setEnd(p, p.childNodes.length)) : (t.setStart(p, 0), t.setEnd(r.startContainer, r.startOffset));
    return !t.toString().replaceAll(ZW, '') && !t.cloneContents().querySelector('img, .k, .pb');
}

let emptied = null; // mảnh chữ đang bị xoá dần

/** true là đã tự xử lý, không để trình duyệt xoá. */
function erasing(back) {
    const r = range();
    if (!r) return true;
    if (!r.collapsed) {
        wipe(r);
        commit('erase');
        return true;
    }
    const p = paraOf(r.startContainer);
    if (!p) return false;
    if (!isAtEdge(r, p, !back)) {
        const run = up(r.startContainer, isInline);
        emptied = run && { p, run: run.cloneNode(false) };
        return false;
    }
    if (back && p.dataset.num) { dropList(p); commit('erase'); return true; }
    if (back && pt(p.style.textIndent) > 0) { p.style.textIndent = '0pt'; commit('erase'); return true; }
    const near = back ? p.previousElementSibling : p.nextElementSibling;
    if (near?.nodeName === 'P') {
        // Tự nối hai đoạn: để trình duyệt nối thì nó chép thêm định dạng của kiểu vào từng chữ.
        back ? merge(near, p) : merge(p, near);
        commit('erase');
        return true;
    }
    if (back && near && isBlank(p) && p.nextElementSibling) { p.remove(); near.nodeName === 'TABLE' && caretAt(near, true); commit('erase'); }
    return true; // cạnh bảng hoặc đầu ô: không nối được với gì
}

root.addEventListener('beforeinput', e => {
    const own = {
        insertParagraph: enter,
        historyUndo: () => travel(-1), historyRedo: () => travel(1),
        formatBold: () => toggle('b'), formatItalic: () => toggle('i'), formatUnderline: () => toggle('u'),
        insertFromDrop: () => { }, insertHorizontalRule: () => { }, insertOrderedList: () => { }, insertUnorderedList: () => { },
    }[e.inputType];
    if (own) {
        e.preventDefault();
        own();
    } else if (e.inputType.startsWith('delete') && !e.isComposing) {
        if (erasing(!e.inputType.endsWith('Forward'))) e.preventDefault();
    } else if (e.inputType.startsWith('insert') && !e.isComposing) {
        erase();
    }
});
root.addEventListener('compositionstart', () => { erase(); composing = true; });
root.addEventListener('compositionend', () => { composing = false; commit('type'); });
root.addEventListener('input', () => {
    if (emptied?.p.isConnected && isBlank(emptied.p) && !lastRun(emptied.p)) { // xoá hết chữ thì trình duyệt bỏ luôn mảnh chữ
        const br = document.createElement('br');
        emptied.run.append(br);
        emptied.p.querySelectorAll('br').forEach(b => b !== br && b.remove());
        emptied.p.append(emptied.run);
        select(emptied.run, 0);
    }
    emptied = null;
    if (!composing) commit('type');
});

const KEYS = {
    'c+KeyB': () => toggle('b'), 'c+KeyI': () => toggle('i'), 'c+KeyU': () => toggle('u'),
    'c+KeyZ': () => travel(-1), 'c+KeyY': () => travel(1), 'cs+KeyZ': () => travel(1),
    'c+KeyL': () => run('align', 'left'), 'c+KeyE': () => run('align', 'center'), 'c+KeyR': () => run('align', 'right'), 'c+KeyJ': () => run('align', 'justify'),
    'c+Digit1': () => run('line', 'a240'), 'c+Digit5': () => run('line', 'a360'), 'c+Digit2': () => run('line', 'a480'),
    'c+BracketRight': () => format('step', 1), 'c+BracketLeft': () => format('step', -1), 'cs+Period': () => format('step', 1), 'cs+Comma': () => format('step', -1),
    'c+Equal': () => run('zoom', 'in'), 'c+NumpadAdd': () => run('zoom', 'in'), 'c+Minus': () => run('zoom', 'out'), 'c+NumpadSubtract': () => run('zoom', 'out'), 'c+Digit0': () => run('zoom', 1),
    'c+KeyM': () => indent(1), 'cs+KeyM': () => indent(-1), 'cs+KeyL': () => list('bullet'), 'c+Space': () => format('clear'),
    'c+KeyF': () => openFind(false), 'c+KeyH': () => openFind(true), '+F3': () => jump(1),
    'c+Enter': () => run('break'), 'c+KeyK': linkDialog, 's+F3': () => changeCase('toggle'), 'cs+KeyC': togglePainter, 'ca+KeyF': () => footnoteDialog(), 'ca+KeyM': () => commentDialog(), 'c+KeyG': () => togglePane(nav), 'c+KeyD': () => fontDialog(), 'cs+KeyV': () => post({ type: 'key', name: 'plain' }), 'cs+KeyK': () => toggle('sc'), 'cs+KeyA': () => toggle('cp'), 'cs+KeyG': countDialog,
    'ca+Digit1': () => heading(1), 'ca+Digit2': () => heading(2), 'ca+Digit3': () => heading(3), 'ca+Digit0': () => heading(0), 'cs+KeyN': () => heading(0),
    // Các phím của phần mềm: WebView2 giữ phím nên phải chuyển ra ngoài.
    'c+KeyS': 'save', 'cs+KeyS': 'saveAs', '+F12': 'saveAs', 'c+KeyO': 'open', 'c+KeyN': 'new', 'c+KeyP': 'print', 'c+KeyW': 'close', 'c+Tab': 'next', 'cs+Tab': 'previous', '+F11': 'full',
};
const heading = n => run('style', n ? Object.keys(styles).find(k => styles[k].heading === n) ?? plain : plain);

addEventListener('keydown', e => {
    if (e.key === 'Escape') {
        if (!dialog.hidden) return closeDialog();
        if (painter) return stopPainter();
        if (menu.hidden && finder.hidden && !picked) post({ type: 'key', name: 'escape' });
        hideMenu();
        if (!finder.hidden) closeFind();
        unpick();
        return;
    }
    const action = !dialog.hidden || e.altKey && !e.ctrlKey || e.getModifierState('AltGraph') ? null : KEYS[`${e.ctrlKey ? 'c' : ''}${e.altKey ? 'a' : ''}${e.shiftKey ? 's' : ''}+${e.code}`];
    const typing = e.target.closest?.('#find, #dlg, #nav, #talk');
    if (action && !(typing && typeof action === 'function' && !/KeyF|KeyH|F3/.test(e.code))) {
        e.preventDefault();
        typeof action === 'string' ? post({ type: 'key', name: action }) : action();
        return;
    }
    if (e.key === 'Tab' && !typing) {
        e.preventDefault();
        tab(e.shiftKey);
    }
});

function tab(back) {
    const r = ready(), cell = cellOf(r.startContainer);
    if (cell) {
        const table = cell.closest('table'), cells = rowsOf(table).flatMap(cellsOf).filter(c => c.dataset.vm !== 'cont');
        const next = cells[cells.indexOf(cell) + (back ? -1 : 1)];
        if (!next && !back) { tableDo('rowBelow'); return; }
        if (next) caretAt(next, true);
        return;
    }
    const p = paraOf(r.startContainer);
    if (p?.dataset.num && isAtEdge(r, p, false) || !r.collapsed && parasIn(r).length > 1 || back) return indent(back ? -1 : 1);
    document.execCommand('insertText', false, '\t');
}

// ---- Chèn ----

function insertInline(node) {
    erase();
    const r = ready();
    let p = paraOf(r.startContainer);
    const spare = isBlank(p) ? p.querySelector('br') : null;
    r.insertNode(node);
    spare?.remove();
    const next = node.nextSibling;
    next ? select(node.parentNode, [...node.parentNode.childNodes].indexOf(next)) : select(node.parentNode, node.parentNode.childNodes.length);
}

const room = () => (page.w - page.left - page.right - 36 * (setup.cols - 1)) / setup.cols;

async function addPicture(blob) {
    if (!/^image\/(png|jpeg|gif|bmp)$/.test(blob.type)) blob = await redraw(blob);
    const data = await new Promise((ok, no) => {
        const reader = new FileReader();
        reader.onload = () => ok(reader.result.slice(reader.result.indexOf(',') + 1));
        reader.onerror = no;
        reader.readAsDataURL(blob);
    });
    const n = `n${session}${++serial}`, img = new Image();
    media[n] = { type: blob.type, data };
    urls[n] = img.src = URL.createObjectURL(blob);
    await img.decode();
    const scale = Math.min(1, room() / (img.naturalWidth / PX), (page.h - page.top - page.bottom) / (img.naturalHeight / PX));
    img.dataset.n = n;
    img.style.width = Math.round(img.naturalWidth / PX * scale * 10) / 10 + 'pt';
    img.style.height = Math.round(img.naturalHeight / PX * scale * 10) / 10 + 'pt';
    return img;
}

async function redraw(blob) {
    const picture = await createImageBitmap(blob), canvas = new OffscreenCanvas(picture.width, picture.height);
    canvas.getContext('2d').drawImage(picture, 0, 0);
    return canvas.convertToBlob({ type: 'image/png' });
}

async function insertPictures(blobs) {
    for (const blob of blobs) {
        try {
            insertInline(await addPicture(blob));
        } catch {
            post({ type: 'error', text: 'Không đọc được ảnh này.' });
        }
    }
    commit('insert');
    reveal();
}

function makeTable(widths, rows) {
    const table = document.createElement('table');
    table.dataset.ts = 'grid';
    const group = table.appendChild(document.createElement('colgroup'));
    for (const w of widths) group.appendChild(document.createElement('col')).style.width = w + 'pt';
    const body = table.appendChild(document.createElement('tbody'));
    for (let r = 0; r < rows; r++) {
        const tr = body.insertRow();
        for (const _ of widths) {
            const td = tr.insertCell();
            td.style.border = '0.5pt solid #000';
            td.append(newPara());
        }
    }
    fit(table);
    return table;
}

const fit = table => table.style.width = [...table.querySelectorAll(':scope > colgroup > col')].reduce((s, c) => s + pt(c.style.width), 0) + 'pt';

function insertTable(rows, columns) {
    const r = ready(), p = paraOf(r.startContainer), cell = cellOf(p);
    const width = cell ? cell.clientWidth / PX / 1 - 12 : room();
    const table = makeTable(Array(columns).fill(Math.floor(width / columns * 10) / 10), rows);
    p.after(table);
    if (table.nextElementSibling?.nodeName !== 'P') table.after(newPara());
    if (isBlank(p) && !('sect' in p.dataset)) p.remove();
    caretAt(table.querySelector('td'));
    commit('insert');
    reveal();
}

function insertBreak() {
    const [p, next] = split();
    if (cellOf(p)) return commit('insert');
    const pb = document.createElement('span');
    pb.className = 'pb';
    pb.contentEditable = 'false';
    p.querySelectorAll('br').forEach(b => { if (isBlank(p)) b.remove(); });
    p.append(pb);
    caretAt(next);
    commit('insert');
    reveal();
}

// ---- Sửa bảng ----

const spanOf = c => +c.dataset.span || 1;

function startsOf(tr) {
    let at = 0;
    const map = new Map();
    for (const c of tr.cells) {
        map.set(c, at);
        at += c.classList.contains('g') ? c.colSpan : spanOf(c);
    }
    return map;
}

function setSpan(c, n) {
    n > 1 ? c.dataset.span = n : delete c.dataset.span;
    c.colSpan = n;
}

function blankCell(like) {
    const td = like.cloneNode(false);
    if (td.dataset.id) td.dataset.base = td.dataset.id;
    delete td.dataset.id;
    delete td.dataset.vm;
    td.className = '';
    td.removeAttribute('rowspan');
    const p = like.querySelector('p'), copy = p ? p.cloneNode(false) : newPara();
    delete copy.dataset.id;
    delete copy.dataset.base;
    delete copy.dataset.sect;
    copy.replaceChildren(document.createElement('br'));
    td.append(copy);
    return td;
}

/** Tính lại ô gộp dọc: ô "cont" bị che, ô "restart" ở trên phủ xuống. */
function respan(table) {
    const rows = rowsOf(table), maps = rows.map(startsOf);
    rows.forEach((tr, r) => {
        for (const c of cellsOf(tr)) {
            c.removeAttribute('rowspan');
            if (c.dataset.vm === 'cont') {
                const above = r > 0 && cellsOf(rows[r - 1]).find(a => maps[r - 1].get(a) === maps[r].get(c) && a.dataset.vm);
                if (!above) c.dataset.vm = 'restart';
            }
            c.classList.toggle('vm', c.dataset.vm === 'cont');
            if (c.dataset.vm !== 'restart') continue;
            let n = 1;
            while (rows[r + n] && cellsOf(rows[r + n]).some(b => maps[r + n].get(b) === maps[r].get(c) && b.dataset.vm === 'cont')) n++;
            if (n > 1) c.rowSpan = n;
        }
    });
}

function rescale(table, total) {
    const cols = [...table.querySelectorAll(':scope > colgroup > col')], now = cols.reduce((s, c) => s + pt(c.style.width), 0);
    if (now > 0) cols.forEach(c => c.style.width = Math.round(pt(c.style.width) * total / now * 10) / 10 + 'pt');
    fit(table);
}

function tableDo(name) {
    const r = ready(), cell = cellOf(r.startContainer);
    if (!cell) return;
    const table = cell.closest('table'), rows = rowsOf(table), tr = cell.parentNode, row = rows.indexOf(tr);
    const group = table.querySelector(':scope > colgroup'), total = [...group.children].reduce((s, c) => s + pt(c.style.width), 0);
    const left = startsOf(tr).get(cell), right = left + spanOf(cell);
    let next = cell;
    if (name === 'rowAbove' || name === 'rowBelow') {
        const below = name === 'rowBelow', last = below ? rows[row + (cell.rowSpan || 1) - 1] : tr;
        const under = below ? rows[rows.indexOf(last) + 1] : last, maps = [startsOf(last), under && startsOf(under)];
        const fresh = last.cloneNode(false);
        if (fresh.dataset.id) fresh.dataset.base = fresh.dataset.id;
        delete fresh.dataset.id;
        delete fresh.dataset.head;
        for (const c of last.cells) {
            if (c.classList.contains('g')) { fresh.append(c.cloneNode(false)); continue; }
            const td = blankCell(c);
            if (under && cellsOf(under).some(u => maps[1].get(u) === maps[0].get(c) && u.dataset.vm === 'cont')) td.dataset.vm = 'cont';
            fresh.append(td);
        }
        below ? last.after(fresh) : last.before(fresh);
        next = cellsOf(fresh)[Math.min(cellsOf(last).length - 1, below ? 0 : cellsOf(tr).indexOf(cell))];
    } else if (name === 'rowDelete') {
        const end = cellOf(r.endContainer), stop = end?.closest('table') === table ? rows.indexOf(end.parentNode) : row;
        const gone = rows.slice(row, Math.max(row, stop) + 1), under = rows[row + gone.length];
        if (gone.length === rows.length) return dropTable(table);
        if (under) {
            const map = startsOf(under);
            for (const c of cellsOf(tr).filter(c => c.dataset.vm === 'restart')) {
                const heir = cellsOf(under).find(u => map.get(u) === startsOf(tr).get(c) && u.dataset.vm === 'cont');
                if (heir) { heir.dataset.vm = 'restart'; heir.replaceChildren(...c.childNodes); }
            }
        }
        gone.forEach(g => g.remove());
        next = cellsOf(under ?? rows[row - 1])[0];
    } else if (name === 'columnLeft' || name === 'columnRight') {
        const at = name === 'columnLeft' ? left : right;
        for (const line of rows) {
            const map = startsOf(line), cells = cellsOf(line);
            const over = cells.find(c => map.get(c) < at && map.get(c) + spanOf(c) > at);
            if (over) { setSpan(over, spanOf(over) + 1); continue; }
            const after = cells.find(c => map.get(c) >= at), near = name === 'columnLeft' ? after ?? cells.at(-1) : cells.findLast(c => map.get(c) < at) ?? cells[0];
            const td = blankCell(near);
            setSpan(td, 1);
            after ? after.before(td) : cells.at(-1).after(td);
            if (line === tr) next = td;
        }
        const like = group.children[name === 'columnLeft' ? left : right - 1];
        name === 'columnLeft' ? like.before(like.cloneNode()) : like.after(like.cloneNode());
        rescale(table, total);
    } else if (name === 'columnDelete') {
        if (right - left >= group.children.length) return dropTable(table);
        for (let at = right - 1; at >= left; at--) {
            for (const line of rows) {
                const map = startsOf(line), over = cellsOf(line).find(c => map.get(c) <= at && map.get(c) + spanOf(c) > at);
                if (over) spanOf(over) > 1 ? setSpan(over, spanOf(over) - 1) : over.remove();
            }
            group.children[at].remove();
        }
        rows.filter(line => !cellsOf(line).length).forEach(line => line.remove());
        if (!rowsOf(table).length) return dropTable(table);
        fit(table);
        next = cellsOf(tr.isConnected ? tr : rowsOf(table)[0])[0];
    } else if (name === 'tableDelete') {
        return dropTable(table);
    }
    respan(table);
    caretAt(next.dataset.vm === 'cont' ? table.querySelector('td:not(.vm)') : next);
    commit('table');
}

function dropTable(table) {
    const near = table.nextElementSibling ?? table.previousElementSibling, box = table.parentNode;
    table.remove();
    tidy(box);
    caretAt(near?.isConnected ? near : box.lastElementChild);
    commit('table');
}

// ---- Dán ----

const KEEP_STYLES = ['font-weight', 'font-style', 'text-decoration-line', 'color', 'background-color', 'vertical-align', 'font-family', 'font-size'];
const PART = 'application/x-n-word';

function copy(e) {
    const r = range();
    if (!r || r.collapsed || e.target.closest?.('#find')) return;
    e.preventDefault();
    const box = document.createElement('div');
    box.append(r.cloneContents());
    if (!box.querySelector('p') && paraOf(r.startContainer)) {
        const span = up(r.startContainer, isInline), text = box.innerHTML;
        if (span) { const s = span.cloneNode(false); s.innerHTML = text; box.replaceChildren(s); }
    }
    e.clipboardData.setData('text/plain', getSelection().toString().replaceAll(ZW, ''));
    const inside = box.innerHTML;
    box.querySelectorAll('img').forEach(i => { const m = media[i.dataset.n]; m ? i.src = `data:${m.type};base64,${m.data}` : i.remove(); });
    e.clipboardData.setData('text/html', box.innerHTML);
    e.clipboardData.setData(PART, session + '|' + inside);
    if (e.type === 'cut') { erase(); commit('cut'); }
}
root.addEventListener('copy', copy);
root.addEventListener('cut', copy);

root.addEventListener('paste', async e => {
    e.preventDefault();
    const data = e.clipboardData, own = data.getData(PART), html = data.getData('text/html'), text = data.getData('text/plain');
    const files = [...data.files].filter(f => f.type.startsWith('image/'));
    if (own.startsWith(session + '|')) return paste(ownBlocks(own.slice(session.length + 1)));
    if (html) return paste(await foreignBlocks(html));
    if (files.length) return insertPictures(files);
    pasteText(text);
});

function pasteText(text) {
    erase();
    text.replace(/\r\n?/g, '\n').replace(/\n$/, '').split('\n').forEach((line, i) => {
        if (i) caretAt(split()[1]);
        if (line) document.execCommand('insertText', false, line);
    });
    commit('paste');
    reveal();
}

function ownBlocks(html) {
    const t = document.createElement('template');
    t.innerHTML = html;
    for (const el of t.content.querySelectorAll('[data-id]')) {
        if (el.classList.contains('kb') || el.closest('.kb')) continue;
        el.dataset.base = el.dataset.id; // bản dán là khối mới, chỉ mượn định dạng của khối gốc
        delete el.dataset.id;
        delete el.dataset.sect;
    }
    t.content.querySelectorAll('.z').forEach(z => z.remove()); // dấu trang, chú thích không được có hai bản
    return [...t.content.childNodes];
}

/** HTML từ trang web, Word, Excel: chỉ lấy chữ, bảng, ảnh và vài định dạng quen thuộc. */
async function foreignBlocks(html) {
    const { blocks, pictures } = convertHtml(html);
    for (const [slot, src] of pictures) {
        try {
            const bytes = Uint8Array.from(atob(src.slice(src.indexOf(',') + 1)), c => c.charCodeAt(0));
            slot.replaceWith(await addPicture(new Blob([bytes], { type: src.slice(5, src.indexOf(';')) })));
        } catch {
            slot.remove();
        }
    }
    return blocks;
}

function convertHtml(html) {
    const source = new DOMParser().parseFromString(html, 'text/html'), pictures = [];
    let lists = 0;
    const convert = (box) => {
        const out = [];
        let p = null;
        const open = () => { if (!p) { p = document.createElement('p'); p.dataset.style = plain; out.push(p); } return p; };
        const walk = (node, css, kind, level) => {
            for (const n of node.childNodes) {
                if (n.nodeType === 3) {
                    let text = n.data.replace(/\u00A0/g, ' ');
                    if (!/pre/.test(n.parentElement?.style.whiteSpace) && !n.parentElement?.closest('pre')) text = text.replace(/[\t\r\n ]+/g, ' ');
                    if (!text.trim() && !p?.textContent) continue;
                    const span = document.createElement('span');
                    Object.entries(css).forEach(([k, v]) => { if (k !== 'link') span.style.setProperty(k, v); });
                    span.textContent = text;
                    if (css.link) { const a = makeLink(css.link); a.append(span); open().append(a); } else open().append(span);
                    continue;
                }
                if (n.nodeType !== 1 || /^(STYLE|SCRIPT|META|LINK|TITLE|HEAD|SVG|BUTTON|INPUT|SELECT|TEXTAREA)$/i.test(n.nodeName) || n.style?.display === 'none') continue;
                const raw = n.getAttribute('style') || '';
                if (/mso-list:\s*Ignore/i.test(raw)) continue;
                if (n.nodeName === 'BR') { open().append(document.createElement('br')); continue; }
                if (n.nodeName === 'IMG') {
                    if (/^data:image\//.test(n.src)) { const slot = document.createElement('span'); pictures.push([slot, n.src]); open().append(slot); }
                    continue;
                }
                if (n.nodeName === 'TABLE') {
                    const table = foreignTable(n, convert);
                    if (table) out.push(table);
                    p = null;
                    continue;
                }
                const own = { ...css };
                for (const name of KEEP_STYLES) {
                    const v = n.style.getPropertyValue(name);
                    if (v && !/inherit|initial|unset|var\(|currentcolor|windowtext|transparent|revert/i.test(v) && !(name === 'font-size' && !/pt|px/.test(v)) && !(name === 'color' && hex(v) === '000000')) own[name] = name === 'font-size' ? pt(v) + 'pt' : name === 'font-family' ? JSON.stringify(fontOf(v)) : v;
                }
                if (/^(B|STRONG|TH)$/.test(n.nodeName) && !n.style.fontWeight) own['font-weight'] = 'bold';
                if (/^(I|EM|CITE)$/.test(n.nodeName)) own['font-style'] = 'italic';
                if (n.nodeName === 'A' && /^(https?|mailto):/i.test(n.getAttribute('href') ?? '')) Object.assign(own, { link: n.getAttribute('href'), color: '#0563C1', 'text-decoration-line': 'underline' });
                if (n.nodeName === 'U') own['text-decoration-line'] = 'underline';
                if (/^(S|STRIKE|DEL)$/.test(n.nodeName)) own['text-decoration-line'] = 'line-through';
                if (/^SU[BP]$/.test(n.nodeName)) own['vertical-align'] = n.nodeName === 'SUP' ? 'super' : 'sub';
                const isBlock = /^(P|DIV|H[1-6]|LI|UL|OL|BLOCKQUOTE|PRE|SECTION|ARTICLE|HEADER|FOOTER|MAIN|DL|DT|DD|FIGURE|HR)$/.test(n.nodeName);
                if (!isBlock) { walk(n, own, kind, level); continue; }
                if (p?.childNodes.length) p = null;
                if (/^[UO]L$/.test(n.nodeName)) { walk(n, own, newList(n.nodeName === 'UL' ? 'bullet' : 'number'), kind ? level + 1 : 0); p = null; continue; }
                open();
                if (/^H[1-6]$/.test(n.nodeName)) p.dataset.style = Object.keys(styles).find(k => styles[k].heading === Math.min(3, +n.nodeName[1])) ?? plain;
                if (n.nodeName === 'LI' && kind) [p.dataset.num, p.dataset.lvl] = [kind, Math.min(8, level)];
                const word = /mso-list:\s*l\d+ level(\d+)/i.exec(raw);
                if (word) [p.dataset.num, p.dataset.lvl] = [lists ||= newList(/[·o§]/.test(n.textContent.trim()[0] ?? '') ? 'bullet' : 'number'), word[1] - 1];
                if (!word) lists = 0;
                if (/^(center|right|justify)$/.test(n.style.textAlign)) p.style.textAlign = n.style.textAlign;
                walk(n, own, kind, level);
                p = null;
            }
        };
        walk(box, {}, null, 0);
        out.forEach(b => { if (b.nodeName === 'P' && !b.childNodes.length) b.append(document.createElement('br')); });
        return out;
    };
    return { blocks: convert(source.body), pictures };
}

function foreignTable(source, convert) {
    const lines = [...source.rows].map(tr => [...tr.cells]).filter(c => c.length);
    const columns = Math.max(0, ...lines.map(l => l.reduce((s, c) => s + c.colSpan, 0)));
    if (!columns || columns > 63) return null;
    const table = makeTable(Array(columns).fill(Math.floor(room() / columns * 10) / 10), lines.length), covered = {};
    rowsOf(table).forEach((tr, r) => {
        const cells = [...tr.cells];
        let c = 0;
        for (const from of lines[r]) {
            while (covered[`${r},${c}`]) cells[c++].dataset.vm = 'cont';
            const cell = cells[c];
            if (!cell) break;
            cell.replaceChildren(...convert(from));
            const wide = Math.min(from.colSpan, columns - c);
            // Ô gộp cả dọc lẫn ngang thì chỉ giữ phần gộp ngang, vì cách đó luôn đúng.
            for (let i = 1; i < wide; i++) cells[c + i].remove();
            if (wide > 1) setSpan(cell, wide);
            else for (let d = 1; d < from.rowSpan && r + d < lines.length; d++) { covered[`${r + d},${c}`] = true; cell.dataset.vm = 'restart'; }
            c += wide;
        }
        while (covered[`${r},${c}`]) cells[c++].dataset.vm = 'cont';
    });
    table.querySelectorAll('td').forEach(tidy);
    respan(table);
    return table;
}

function paste(nodes) {
    nodes = nodes.filter(n => n.nodeType === 1 || n.data?.trim());
    if (!nodes.length) return;
    const isBlock = n => n.nodeName === 'P' || n.nodeName === 'TABLE' || n.classList?.contains('kb');
    const blocks = nodes.filter(isBlock);
    if (!blocks.length || blocks.length === 1 && blocks[0].nodeName === 'P' && !blocks[0].dataset.num && nodes.length === 1) {
        const f = document.createDocumentFragment(), end = document.createTextNode(ZW);
        f.append(...(blocks.length ? blocks[0].childNodes : nodes), end);
        const outer = up(ready().startContainer, isInline);
        insertInline(f.childNodes.length ? wrapFragment(f) : end);
        if (outer) flatten(paraOf(end));
        select(end, 1);
    } else {
        const [a, b] = split();
        let last = blocks.at(-1);
        if (!isBlank(a) && blocks[0].nodeName === 'P') a.append(...blocks.shift().childNodes);
        a.after(...blocks);
        if (isBlank(a)) a.remove();
        if (!blocks.includes(last)) last = a;
        const end = document.createTextNode(ZW);
        if (last.nodeName === 'P') {
            last.append(end);
            if (!isBlank(b)) last.append(...b.childNodes);
            if ('sect' in b.dataset) last.dataset.sect = '';
            b.remove();
            select(end, 1);
        } else {
            caretAt(b);
        }
    }
    commit('paste');
    reveal();
}

function wrapFragment(f) {
    const holder = document.createElement('span');
    holder.append(f);
    return holder;
}

/** Chữ dán nằm lọt trong chữ cũ thì tách ra, để không thừa hưởng gạch chân hay màu nền của chỗ dán. */
function flatten(p) {
    if (!p) return;
    for (const holder of p.querySelectorAll('span:not([class]):not([style]):not([data-r])')) {
        const outer = holder.parentNode;
        if (!isInline(outer)) { holder.replaceWith(...holder.childNodes); continue; }
        isolate(holder);
        if (holder.textContent.replaceAll(ZW, '') && [...holder.children].some(c => c.dataset.r !== undefined || c.getAttribute('style'))) {
            let top = holder;
            while (isInline(top.parentNode)) top = top.parentNode;
            top.replaceWith(...holder.childNodes);
        } else {
            holder.replaceWith(...holder.childNodes);
        }
    }
}

addEventListener('dragover', e => { e.preventDefault(); e.dataTransfer.dropEffect = [...e.dataTransfer.items].some(i => i.kind === 'file') ? 'copy' : 'none'; });
addEventListener('drop', e => {
    e.preventDefault();
    const pictures = [...e.dataTransfer.files].filter(f => f.type.startsWith('image/'));
    if (!pictures.length) return;
    const r = document.caretRangeFromPoint(e.clientX, e.clientY);
    if (r && paraOf(r.startContainer)) select(r.startContainer, r.startOffset);
    insertPictures(pictures);
});

// ---- Ảnh: chọn và kéo góc để đổi cỡ ----

function place() {
    if (!picked?.isConnected) return unpick();
    const a = picked.getBoundingClientRect(), b = stage.getBoundingClientRect();
    Object.assign(pick.style, { left: (a.left - b.left) / zoom + 'px', top: (a.top - b.top) / zoom + 'px', width: a.width / zoom + 'px', height: a.height / zoom + 'px' });
    pick.hidden = false;
}

function unpick() {
    picked = null;
    pick.hidden = true;
}

root.addEventListener('mousedown', e => {
    if (e.target.nodeName === 'IMG' && !e.target.closest('.k, .kb')) {
        e.preventDefault();
        root.focus({ preventScroll: true });
        picked = e.target;
        const i = [...picked.parentNode.childNodes].indexOf(picked);
        select(picked.parentNode, i, picked.parentNode, i + 1);
        place();
    } else {
        unpick();
    }
});

pick.firstElementChild.addEventListener('pointerdown', e => {
    e.preventDefault();
    const handle = e.currentTarget, x = e.clientX, width = picked.getBoundingClientRect().width / zoom, ratio = picked.offsetHeight / picked.offsetWidth;
    handle.setPointerCapture(e.pointerId);
    const move = m => {
        const w = Math.max(12, Math.min(room() * PX, width + (m.clientX - x) / zoom));
        picked.style.width = Math.round(w / PX * 10) / 10 + 'pt';
        picked.style.height = Math.round(w * ratio / PX * 10) / 10 + 'pt';
        place();
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', () => { handle.removeEventListener('pointermove', move); commit('picture'); }, { once: true });
});

// Bấm vào lề giấy thì con trỏ về dòng gần nhất.
sheets.addEventListener('mousedown', e => {
    e.preventDefault();
    root.focus({ preventScroll: true });
    const box = root.getBoundingClientRect();
    const r = document.caretRangeFromPoint(Math.min(box.right - 2, Math.max(box.left + 2, e.clientX)), Math.min(box.bottom - 2, Math.max(box.top + 2, e.clientY)));
    if (r && paraOf(r.startContainer)) select(r.startContainer, r.startOffset);
    else caretAt(root.lastElementChild, true);
});

// ---- Tìm và thay thế ----

let hits = [], here = -1;

/** Mọi chỗ có đoạn chữ này. */
function matches(what, exact) {
    const fold = s => exact ? s : s.toLowerCase(), found = [];
    what = what.normalize('NFC');
    if (!what) return found;
    for (const p of root.querySelectorAll('p')) {
        if (p.closest('.kb')) continue;
        const nodes = [];
        let text = '';
        const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT, n => isLocked(n) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT);
        while (walker.nextNode()) {
            const n = walker.currentNode;
            if (n.nodeType === 3) { nodes.push([n, text.length]); text += n.data; } else if (n.nodeName === 'BR' || n.nodeName === 'IMG') text += '\uFFFC';
        }
        const where = i => { const [n, start] = nodes.findLast(([, s]) => s <= i); return [n, Math.min(n.length, i - start)]; };
        const whole = fold(text), key = fold(what);
        for (let i = whole.indexOf(key); i >= 0; i = whole.indexOf(key, i + key.length)) {
            const r = document.createRange();
            r.setStart(...where(i));
            const [n, o] = where(i + key.length - 1);
            r.setEnd(n, o + 1);
            found.push(r);
        }
    }
    return found;
}

function search(keep = false) {
    hits = matches($('what').value, $('case').checked);
    if (!keep) here = -1;
    here = Math.min(here, hits.length - 1);
    paint();
}

function paint() {
    CSS.highlights?.set('find', new Highlight(...hits));
    CSS.highlights?.set('here', new Highlight(...hits.slice(here, here + 1).filter(() => here >= 0)));
    $('count').textContent = !$('what').value ? '' : hits.length ? `${here + 1}/${hits.length}` : 'Không có';
}

function jump(by) {
    if (finder.hidden) return openFind(false);
    search(true);
    if (!hits.length) return;
    if (here < 0) {
        const from = range();
        here = from ? hits.findIndex(h => h.compareBoundaryPoints(Range.START_TO_START, from) >= 0) : 0;
        if (here < 0) here = 0;
        if (by < 0) here = (here - 1 + hits.length) % hits.length;
    } else {
        here = (here + by + hits.length) % hits.length;
    }
    paint();
    const box = hits[here].getBoundingClientRect();
    if (box.top < 60 || box.bottom > innerHeight - 40) scrollBy(0, box.top - innerHeight / 3);
}

function swap(r, text) {
    const { startContainer: a, startOffset: i, endContainer: b, endOffset: j } = r;
    if (a === b) { a.replaceData(i, j - i, text); return; }
    r.deleteContents();
    a.insertData(i, text);
}

function replace(all) {
    search(true);
    if (!hits.length) return;
    if (!all && here < 0) return jump(1);
    const text = $('to').value, n = hits.length;
    if (all) {
        [...hits].reverse().forEach(h => swap(h, text));
        post({ type: 'replaced', count: n });
    } else {
        swap(hits[here], text);
    }
    commit('replace');
    if (!all) { here--; jump(1); } else search();
}

function openFind(withReplace) {
    const chosen = getSelection().toString().trim();
    finder.hidden = false;
    $('with').hidden = !withReplace;
    if (chosen && !chosen.includes('\n') && chosen.length < 100) $('what').value = chosen;
    $('what').focus();
    $('what').select();
    search();
}

function closeFind() {
    finder.hidden = true;
    const hit = hits[here];
    hits = [];
    here = -1;
    paint();
    root.focus({ preventScroll: true });
    if (hit) select(hit.startContainer, hit.startOffset, hit.endContainer, hit.endOffset);
}

$('what').addEventListener('input', () => { search(); if (hits.length) jump(1); });
$('case').addEventListener('change', () => search());
$('next').onclick = () => jump(1);
$('prev').onclick = () => jump(-1);
$('close').onclick = closeFind;
$('one').onclick = () => replace(false);
$('all').onclick = () => replace(true);
finder.addEventListener('keydown', e => {
    if (e.key !== 'Enter' || e.target.nodeName === 'BUTTON') return;
    e.preventDefault();
    e.target.id === 'to' ? replace(false) : jump(e.shiftKey ? -1 : 1);
});

// ---- Menu chuột phải: thanh công cụ nhỏ ở trên, danh sách lệnh ở dưới, như Word ----

const ICONS = {
    cut: '<circle cx="6" cy="6" r="3"/><path d="M8.12 8.12 12 12M20 4 8.12 15.88"/><circle cx="6" cy="18" r="3"/><path d="M14.8 14.8 20 20"/>',
    copy: '<rect x="8" y="8" width="14" height="14" rx="2"/><path d="M4 16a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2"/>',
    paste: '<rect x="8" y="2" width="8" height="4" rx="1"/><path d="M8 4H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2h-2"/>',
    keep: '<path d="M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"/><rect x="8" y="2" width="8" height="4" rx="1"/><path d="M8 11h8M8 14h8M8 17h5"/>',
    text: '<path d="M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"/><rect x="8" y="2" width="8" height="4" rx="1"/><path d="m8.5 18 3.5-8 3.5 8M9.8 15h4.4"/>',
    font: '<path d="m4 20 8-16 8 16M7 14h10"/>',
    para: '<path d="M21 6H3M17 12H3M21 18H3"/>',
    search: '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
    translate: '<path d="m5 8 6 6M4 14l6-6 2-3M2 5h12M7 2h1M22 22l-5-10-5 10M14 18h6"/>',
    link: '<path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71"/><path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71"/>',
    unlink: '<path d="m18.84 12.25 1.72-1.71a5 5 0 0 0-7.07-7.07l-1.72 1.71M5.17 11.75l-1.71 1.71a5 5 0 0 0 7.07 7.07l1.71-1.71M8 2v3M2 8h3M16 19v3M19 16h3"/>',
    comment: '<path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2zM12 7v6M9 10h6"/>',
    table: '<rect x="3" y="3" width="18" height="18" rx="2"/><path d="M3 9h18M3 15h18M12 3v18"/>',
    merge: '<rect x="3" y="3" width="18" height="18" rx="2"/><path d="M3 9h18M3 15h18M7.5 12h9"/>',
    edit: '<path d="M12 20h9M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4z"/>',
    trash: '<path d="M3 6h18M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2"/>',
    refresh: '<path d="M21 12a9 9 0 1 1-3-6.7L21 8M21 3v5h-5"/>',
    bullet: '<path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01"/>',
    number: '<path d="M10 6h11M10 12h11M10 18h11M4 6h1v4M4 10h2M6 18H4c0-1 2-2 2-3s-1-1.5-2-1"/>',
    brush: '<path d="M18.37 2.63 14 7l-1.6-1.6a2 2 0 0 0-2.8 0L8 7l9 9 1.6-1.6a2 2 0 0 0 0-2.8L17 10l4.4-4.4a2.1 2.1 0 1 0-3-3zM9 8c-2 3-4 3.5-7 4l8 10c2-1 6-5 6-7"/>',
    mark: '<path d="m9 11-6 6v3h9l3-3M22 12l-4.6 4.6a2 2 0 0 1-2.8 0l-5.2-5.2a2 2 0 0 1 0-2.8L14 4"/>',
};
const icon = name => `<svg viewBox="0 0 24 24" aria-hidden="true">${ICONS[name] ?? ''}</svg>`;
const SWATCHES = ['000000', '44546A', '4472C4', '00B0F0', '70AD47', 'FFC000', 'ED7D31', 'FF0000', 'C00000', '7030A0', '7F7F7F', 'D9D9D9', 'B4C6E7', 'BDD7EE', 'C6E0B4', 'FFE699', 'F8CBAD', 'FFFF00', '00FF00', 'FF00FF'];
let gallery = [], fonts = [];

function closeDrop() {
    menu.querySelector('.drop')?.remove();
    if (window.Highlight) CSS.highlights.delete('kept');
}

function hideMenu() {
    menu.hidden = true;
    closeDrop();
}

/** Tên bắt đầu bằng chữ đã gõ đứng trước, rồi tới tên có một từ bắt đầu như vậy, sau cùng là tên chỉ chứa chữ đó. Không phân biệt hoa thường, dấu. */
function findNames(options, query) {
    const flat = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replaceAll('đ', 'd'), q = flat(query.trim());
    if (!q) return options;
    const rank = text => { const t = flat(text); return t.startsWith(q) ? 0 : t.includes(' ' + q) ? 1 : t.includes(q) ? 2 : 3; };
    return options.map(o => [o, rank(o[1])]).filter(o => o[1] < 3).sort((a, b) => a[1] - b[1]).map(o => o[0]);
}

function menuButton(className, title, html, click) {
    const b = document.createElement('button');
    [b.type, b.className, b.title, b.innerHTML] = ['button', className, title, html];
    if (title) b.setAttribute('aria-label', title);
    b.onmousedown = e => e.preventDefault(); // giữ vùng chọn
    b.onclick = click;
    return b;
}

/** Thanh công cụ nhỏ: bấm xong vẫn mở để bấm tiếp. */
function miniBar() {
    const bar = document.createElement('div'), top = document.createElement('div'), low = document.createElement('div'), colors = document.createElement('div'), marks = [];
    bar.className = 'mini';
    colors.className = 'colors';
    colors.hidden = true;
    const act = (name, value) => { refocus(); run(name, value); show(); };
    // Danh sách tự vẽ thay cho <select>: của trình duyệt có viền đen dày và rộng theo tên dài nhất.
    const choose = (title, className, options, name, hint) => {
        const box = menuButton('pick ' + className, title, '<span></span><i>▾</i>', () => {
            const old = menu.querySelector('.drop');
            closeDrop();
            if (old?.dataset.for === name) return;
            const drop = document.createElement('div'), list = document.createElement('div'), search = hint && document.createElement('input');
            [drop.className, drop.dataset.for, list.className] = ['drop', name, 'rows'];
            let here = 0;
            const light = i => {
                const rows = list.querySelectorAll('button');
                if (!rows.length) return;
                rows[here]?.classList.remove('here');
                here = Math.max(0, Math.min(i, rows.length - 1));
                rows[here].classList.add('here');
                rows[here].scrollIntoView({ block: 'nearest' });
            };
            const fill = found => {
                list.replaceChildren(...found.map(([id, text], i) => {
                    const row = menuButton(id === box.value ? 'on' : '', text, '', () => { closeDrop(); act(name, id); });
                    row.textContent = text;
                    if (search) row.onmousemove = () => { if (here !== i) light(i); };
                    return row;
                }));
                if (!found.length) list.append(Object.assign(document.createElement('p'), { textContent: 'Không có phông này' }));
            };
            fill(box.options);
            if (search) {
                Object.assign(search, { placeholder: hint, spellcheck: false, autocomplete: 'off' });
                search.setAttribute('aria-label', hint);
                search.oninput = () => { fill(findNames(box.options, search.value)); here = 0; light(0); };
                search.onkeydown = e => {
                    if (e.isComposing) return;
                    const by = { ArrowDown: 1, ArrowUp: -1, PageDown: 7, PageUp: -7 }[e.key];
                    if (by) light(here + by);
                    else if (e.key === 'Enter') list.querySelector('.here')?.click();
                    else if (e.key === 'Escape') { closeDrop(); refocus(); }
                    else return;
                    e.preventDefault();
                    e.stopPropagation(); // Esc chỉ đóng danh sách, còn menu thì giữ
                };
                drop.append(search);
            }
            drop.append(list);
            menu.append(drop);
            // Có ô gõ thì đè lên đúng ô chọn, như gõ thẳng vào nó.
            const at = box.getBoundingClientRect(), start = search ? at.top : at.bottom + 2, under = innerHeight - start - 8;
            const most = Math.min(search ? 290 : 260, Math.max(under, 160));
            drop.style.width = at.width + 'px';
            drop.style.maxHeight = most + 'px';
            drop.style.left = at.left + 'px';
            drop.style.top = Math.max(4, Math.min(start, innerHeight - drop.offsetHeight - 8)) + 'px';
            const on = box.options.findIndex(o => o[0] === box.value);
            if (search) {
                if (lastRange && !lastRange.collapsed && window.Highlight) CSS.highlights.set('kept', new Highlight(lastRange.cloneRange())); // ô gõ giữ bàn phím, vẫn thấy chữ đang chọn
                light(on);
                search.focus({ preventScroll: true });
            } else {
                list.children[on]?.scrollIntoView({ block: 'nearest' });
            }
        });
        box.options = [...options];
        return box;
    };
    const button = (title, html, name, value, isOn) => {
        const b = menuButton('', title, html, () => act(name, value));
        if (isOn) marks.push([b, isOn]);
        return b;
    };
    const color = (title, html, name, none) => menuButton('', title, html, () => {
        closeDrop();
        if (!colors.hidden && colors.dataset.for === name) { colors.hidden = true; return; }
        colors.dataset.for = name;
        const pickColor = value => { colors.hidden = true; act(name, value); };
        colors.replaceChildren(menuButton('none', none, none, () => pickColor(null)), ...SWATCHES.map(c => { const b = menuButton('dot', '#' + c, '', () => pickColor(c)); b.style.background = '#' + c; return b; }));
        colors.hidden = false;
        menu.style.top = Math.max(4, Math.min(parseFloat(menu.style.top), innerHeight - menu.offsetHeight - 8)) + 'px';
    });
    const family = choose('Phông chữ', 'family', fonts.map(f => [f, f]), 'font', 'Gõ tên phông…');
    const size = choose('Cỡ chữ', 'size', [8, 9, 10, 10.5, 11, 12, 13, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72].map(n => [String(n), String(n).replace('.', ',')]), 'size');
    const style = choose('Kiểu', 'style', gallery, 'style');
    const brush = menuButton('', 'Chổi định dạng', icon('brush'), () => { hideMenu(); refocus(); run('painter'); });
    top.append(family, size, button('Tăng cỡ chữ', 'A<sup>▴</sup>', 'step', 1), button('Giảm cỡ chữ', 'A<sup>▾</sup>', 'step', -1), brush);
    low.append(button('Đậm', '<b>B</b>', 'bold', null, s => s.bold), button('Nghiêng', '<i>I</i>', 'italic', null, s => s.italic), button('Gạch chân', '<u>U</u>', 'underline', null, s => s.underline),
        color('Tô sáng chữ', `<span class="ink" style="--ink:#FFFF00">${icon('mark')}</span>`, 'highlight', 'Không tô'), color('Màu chữ', '<span class="ink" style="--ink:#FF0000">A</span>', 'color', 'Tự động'),
        button('Gạch đầu dòng', icon('bullet'), 'list', 'bullet', s => s.list === 'bullet'), button('Đánh số', icon('number'), 'list', 'number', s => s.list === 'number'), style);
    const put = (box, value, text = value) => {
        if (!box.options.some(o => o[0] === value)) box.options.unshift([value, text]);
        box.value = value;
        box.firstChild.textContent = box.options.find(o => o[0] === value)[1];
    };
    const show = () => {
        const now = status();
        put(family, now.font);
        put(size, String(now.size), String(now.size).replace('.', ','));
        put(style, now.style, styles[now.style]?.name ?? now.style);
        for (const [b, isOn] of marks) b.classList.toggle('on', !!isOn(now));
    };
    bar.append(top, low, colors);
    show();
    return bar;
}

/** Mở trang web với phần chữ đang chọn; người dùng tự bấm thì mới gửi đi. */
const onWeb = (url, most) => () => post({ type: 'link', url: url + encodeURIComponent(getSelection().toString().replaceAll(ZW, '').trim().slice(0, most)) });

/** @param entries [tên, lệnh, biểu tượng, tắt] ; lệnh là mảng thì mở nhánh con; null là vạch ngăn. */
function menuList(entries) {
    const list = document.createElement('div');
    list.className = 'list';
    let branch = null;
    const close = () => { branch?.remove(); branch = null; };
    list.append(...entries.map(entry => {
        if (!entry) return document.createElement('hr');
        if (entry instanceof Node) return entry;
        const [text, work, name, isOff] = entry, isBranch = Array.isArray(work);
        const b = menuButton('', '', icon(name), () => { if (!isBranch) { hideMenu(); refocus(); work(); } else open(); });
        b.setAttribute('role', 'menuitem');
        b.append(text);
        b.disabled = !!isOff;
        const open = () => {
            close();
            branch = menuList(work);
            branch.classList.add('branch');
            menu.append(branch);
            const at = b.getBoundingClientRect();
            const left = at.right + branch.offsetWidth + 4 < innerWidth ? at.right + 2 : at.left - branch.offsetWidth - 2;
            [branch.style.left, branch.style.top] = [Math.max(4, left) + 'px', Math.max(4, Math.min(at.top - 5, innerHeight - branch.offsetHeight - 8)) + 'px'];
        };
        if (isBranch) b.classList.add('more');
        b.onmouseenter = () => isBranch ? open() : close();
        return b;
    }));
    return list;
}

function pasteRow() {
    const row = document.createElement('div'), head = document.createElement('div');
    [row.className, head.className] = ['paste', 'head'];
    head.innerHTML = icon('paste') + '<b>Tùy chọn Dán:</b>';
    row.append(head, ...[['Giữ Định dạng Gốc', 'keep', 'paste'], ['Chỉ Giữ Văn bản', 'text', 'plain']].map(([title, name, press]) => menuButton('', title, icon(name), () => { hideMenu(); refocus(); post({ type: 'key', name: press }); })));
    return row;
}

addEventListener('contextmenu', e => {
    e.preventDefault();
    if (menu.contains(e.target)) return;
    if (!root.contains(e.target)) return hideMenu();
    const inTable = cellOf(e.target), chosen = range();
    // Bấm ngoài phần đang chọn thì con trỏ dời tới chỗ bấm, như Word.
    const isInside = chosen && !chosen.collapsed && [...chosen.getClientRects()].some(b => e.clientX >= b.left - 1 && e.clientX <= b.right + 1 && e.clientY >= b.top - 1 && e.clientY <= b.bottom + 1);
    if (!isInside && !(inTable && chosen && !chosen.collapsed && inTable.contains(chosen.startContainer))) {
        const r = document.caretRangeFromPoint(e.clientX, e.clientY);
        if (r && paraOf(r.startContainer) && !r.startContainer.parentElement?.closest('.k')) select(r.startContainer, r.startOffset);
    }
    lastRange = range()?.cloneRange() ?? lastRange;
    const isEmpty = !lastRange || lastRange.collapsed, img = e.target.nodeName === 'IMG' ? e.target : null;
    const a = linkOf(e.target), locked = up(e.target, n => n.classList.contains('kb')), note = e.target.closest('.fn'), math = e.target.closest('.eq');
    const entries = [['Cắt', () => post({ type: 'key', name: 'cut' }), 'cut', isEmpty && !picked], ['Sao chép', () => post({ type: 'key', name: 'copy' }), 'copy', isEmpty && !picked], pasteRow(), null];
    if (locked) {
        if (locked.matches('.toc, [data-old="toc"]')) entries.push(['Cập nhật Mục lục', toc, 'refresh']);
        entries.push(['Xoá phần này', () => { const next = locked.nextElementSibling ?? locked.previousElementSibling; locked.remove(); tidy(root); caretAt(next?.isConnected ? next : root.firstElementChild); commit('erase'); }, 'trash']);
    } else if (note) {
        entries.push(['Sửa Cước chú…', () => footnoteDialog(note), 'edit'], ['Xoá Cước chú', () => { note.remove(); commit('erase'); }, 'trash']);
    } else if (img) {
        const make = madeOf(img);
        if (make) entries.push(['Sửa Hình…', () => drawDialog(make.kind, make, img), 'edit']);
        entries.push(['Chèn Chú thích ảnh…', captionDialog, 'comment'], ['Đoạn văn…', paragraphDialog, 'para'], ['Nối kết…', linkDialog, 'link'], ['Xoá ảnh', () => { unpick(); const p = paraOf(img); img.remove(); if (p && isBlank(p)) hold(p); commit('erase'); }, 'trash']);
    } else {
        if (math?.dataset.q !== undefined) entries.push(['Sửa Phương trình…', () => mathDialog(math), 'edit']);
        if (inTable) {
            entries.push(['Chèn', [['Chèn Cột vào Bên trái', () => tableDo('columnLeft')], ['Chèn Cột vào Bên phải', () => tableDo('columnRight')], ['Chèn Hàng vào Bên trên', () => tableDo('rowAbove')], ['Chèn Hàng vào Bên dưới', () => tableDo('rowBelow')]], 'table'],
                ['Xoá', [['Xoá Hàng', () => tableDo('rowDelete')], ['Xoá Cột', () => tableDo('columnDelete')], ['Xoá Bảng', () => tableDo('tableDelete')]], 'trash'],
                ['Phối Ô', mergeCells, 'merge'], ['Tách Ô…', splitCell, 'table'], ['Thuộc tính Bảng…', tableDialog, 'edit'], null);
        }
        entries.push(['Phông chữ…', fontDialog, 'font'], ['Đoạn văn…', paragraphDialog, 'para']);
        if (paraOf(e.target)?.dataset.num) entries.push(['Bắt đầu lại từ 1', () => restartList(1), 'number']);
        entries.push(null, ['Tra cứu trên web', onWeb('https://www.bing.com/search?q=', 200), 'search', isEmpty], ['Dịch trên web', onWeb('https://translate.google.com/?sl=auto&tl=vi&text=', 1500), 'translate', isEmpty], null);
        if (a?.title) entries.push(['Mở Nối kết', () => followLink(a.title), 'link'], ['Loại bỏ Nối kết', unlink, 'unlink']);
        entries.push([a ? 'Sửa Nối kết…' : 'Nối kết…', linkDialog, 'link'], ['Chú thích Mới', () => commentDialog(), 'comment']);
    }
    const list = menuList(entries), bar = locked || img ? null : miniBar();
    menu.replaceChildren(...(bar ? [bar] : []), list);
    menu.hidden = false;
    // Danh sách mở ngay chỗ bấm, thanh nhỏ nằm trên; sát mép trên thì đẩy cả hai xuống.
    const above = bar ? bar.offsetHeight + 8 : 0;
    menu.style.left = Math.max(4, Math.min(e.clientX, innerWidth - menu.offsetWidth - 8)) + 'px';
    menu.style.top = Math.max(4, Math.min(e.clientY - above, innerHeight - menu.offsetHeight - 8)) + 'px';
});
addEventListener('mousedown', e => { if (!menu.contains(e.target)) hideMenu(); });
addEventListener('scroll', hideMenu);
addEventListener('blur', hideMenu);

// ---- Dàn trang ----

const canPage = CSS.supports('column-wrap', 'wrap') && CSS.supports('column-height', '10px');
let pages = 1;

function setPage() {
    const top = page.top * PX, height = (page.h - page.top - page.bottom) * PX;
    Object.assign(root.style, { left: page.left * PX + 'px', top: top + 'px', width: (page.w - page.left - page.right) * PX + 'px', minHeight: height + 'px' });
    if (canPage) {
        root.style.setProperty('column-width', room() * PX - 0.05 + 'px');
        root.style.setProperty('column-count', setup.cols);
        root.style.setProperty('column-gap', setup.cols > 1 ? 36 * PX + 'px' : '0');
        root.style.setProperty('column-height', height + 'px');
        root.style.setProperty('column-wrap', 'wrap');
        root.style.setProperty('row-gap', (page.top + page.bottom) * PX + GAP + 'px');
    }
}

function layout() {
    const tall = page.h * PX + GAP, width = page.w * PX;
    let height = tall - GAP;
    if (canPage) {
        pages = Math.max(1, Math.ceil((root.offsetHeight + (page.top + page.bottom) * PX + GAP - 1) / tall));
    } else {
        pages = 1; // WebView2 cũ chưa chia trang được: một tờ giấy dài
        height = Math.max(height, root.offsetHeight + (page.top + page.bottom) * PX);
    }
    while (sheets.children.length > pages) sheets.lastChild.remove();
    while (sheets.children.length < pages) sheets.append(document.createElement('div'));
    [...sheets.children].forEach((s, i) => { Object.assign(s.style, { top: i * tall + 'px', width: width + 'px', height: height + 'px' }); dress(s, i); });
    stage.style.transform = `scale(${zoom})`;
    wrap.style.width = width * zoom + 'px';
    wrap.style.height = (pages * (height + GAP) - GAP) * zoom + 'px';
    if (picked) place();
}

function setZoom(to) {
    const steps = [0.5, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 2, 3], middle = (scrollY + innerHeight / 2) / zoom;
    const next = to === 'in' ? steps.find(s => s > zoom + 0.001) ?? 3 : to === 'out' ? steps.findLast(s => s < zoom - 0.001) ?? 0.5 : to === 'width' ? (document.body.clientWidth - (nav.hidden ? 0 : 270) - (talk.hidden && proof.hidden ? 0 : 290) - 40) / (page.w * PX) : to === 'page' ? (innerHeight - 40) / (page.h * PX) : +to;
    zoom = Math.min(3, Math.max(0.4, next));
    layout();
    scrollTo(scrollX, middle * zoom - innerHeight / 2);
    tell();
}
addEventListener('wheel', e => { if (e.ctrlKey) { e.preventDefault(); setZoom(e.deltaY < 0 ? 'in' : 'out'); } }, { passive: false });

// ---- Báo tình trạng cho dải công cụ ----

let telling = false, words = 0, counting = 0;

function after() {
    layout();
    if (!finder.hidden) search(true);
    if (!proof.hidden) { clearTimeout(proofing); proofing = setTimeout(showProof, 600); }
    clearTimeout(counting);
    counting = setTimeout(() => {
        words = 0;
        for (const p of root.querySelectorAll('p')) words += p.textContent.replaceAll(ZW, '').match(/\S+/g)?.length ?? 0;
        showNav();
        tell();
    }, 400);
    tell();
}

function tell() {
    if (telling) return;
    telling = true;
    requestAnimationFrame(() => {
        telling = false;
        post(status());
    });
}

function status() {
    const r = range(), p = r && paraOf(r.startContainer);
    let node = r?.startContainer;
    if (r && !r.collapsed && node.nodeType === 3 && r.startOffset === node.length) node = p ? textsAfter(p, node) ?? node : node;
    const now = seen(node && p ? node : root.querySelector('p') ?? root), s = p && getComputedStyle(p);
    const box = r && (r.getClientRects()[0] ?? p?.getBoundingClientRect()), top = stage.getBoundingClientRect().top;
    return {
        type: 'state', bold: now.b, italic: now.i, underline: now.u, strike: now.s, font: now.f, size: now.z, color: now.c, highlight: now.h, raise: now.v,
        style: p?.dataset.style ?? plain, align: s ? { start: 'left', end: 'right' }[s.textAlign] ?? s.textAlign : 'left', list: p ? kindOf(p) : '',
        line: p ? +(getComputedStyle(p).getPropertyValue('--k') || 1) : 1, table: !!(p && cellOf(p)),
        page: box ? Math.min(pages, Math.max(1, Math.floor((box.top - top) / zoom / (page.h * PX + GAP)) + 1)) : 1, pages, words, zoom,
        undo: at > 0, redo: at < history.length - 1, dirty: !!history[at] && history[at].version !== savedVersion, version: history[at]?.version ?? 0, painting: !!painter, nav: !nav.hidden, talk: !talk.hidden, proof: !proof.hidden, marks: root.classList.contains('marks'), grid: !root.classList.contains('nogrid'), linked: !!(p && linkOf(node)), chosen: !!r && !r.collapsed,
    };
}

function textsAfter(p, node) {
    const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
    walker.currentNode = node;
    return walker.nextNode();
}

document.addEventListener('selectionchange', () => {
    const s = getSelection();
    if (s.rangeCount && root.contains(s.getRangeAt(0).commonAncestorContainer)) {
        lastRange = s.getRangeAt(0).cloneRange();
        tell();
    }
});

// ---- Hộp thoại ----

const dialog = $('dlg');

function refocus() {
    root.focus({ preventScroll: true });
    if (lastRange && root.contains(lastRange.commonAncestorContainer)) select(lastRange.startContainer, lastRange.startOffset, lastRange.endContainer, lastRange.endOffset);
}

function closeDialog() {
    dialog.hidden = true;
    refocus();
}

/**
 * Hỏi vài ô rồi làm.
 * @param fields mỗi ô: { id, label, type: 'text' | 'number' | 'area' | 'check' | 'select' | 'info', value, options: [[mã, tên]], unit }
 * @param done nhận { id: giá trị }; trả về một câu nếu chưa làm được
 */
function ask(title, fields, done, accept = 'Đồng ý') {
    if (dialog.hidden) lastRange = range()?.cloneRange() ?? lastRange; // chỗ sẽ quay lại sau khi đóng
    const form = document.createElement('form'), head = document.createElement('h2'), error = document.createElement('p'), bar = document.createElement('div');
    head.textContent = title;
    error.className = 'error';
    form.append(head);
    const inputs = {};
    for (const f of fields) {
        const label = document.createElement('label'), text = document.createElement('span');
        text.textContent = f.label;
        label.append(text);
        if (f.type === 'info') {
            label.className = 'info';
        } else {
            const input = document.createElement(f.type === 'area' ? 'textarea' : f.type === 'select' ? 'select' : 'input');
            if (f.type === 'check') { input.type = 'checkbox'; input.checked = !!f.value; label.className = 'check'; }
            else if (f.type === 'number') { input.inputMode = 'decimal'; input.value = f.value === null || f.value === undefined ? '' : String(f.value).replace('.', ','); }
            else if (f.type === 'select') { for (const [id, name] of f.options) input.add(new Option(name, id)); input.value = f.value; }
            else input.value = f.value ?? '';
            if (f.type === 'color') input.type = 'color';
            if (f.type === 'area') input.rows = f.rows ?? 3;
            if (f.hint) input.placeholder = f.hint;
            label.append(input);
            if (f.unit) { const u = document.createElement('i'); u.textContent = f.unit; label.append(u); }
            inputs[f.id] = [f, input];
        }
        form.append(label);
    }
    const button = (text, type, click) => {
        const b = document.createElement('button');
        [b.type, b.textContent] = [type, text];
        if (click) b.onclick = click;
        bar.append(b);
    };
    if (done) button('Huỷ', 'button', closeDialog);
    button(done ? accept : 'Đóng', 'submit');
    bar.className = 'bar';
    form.append(error, bar);
    form.onsubmit = e => {
        e.preventDefault();
        const values = {};
        for (const [id, [f, input]] of Object.entries(inputs)) {
            values[id] = f.type === 'check' ? input.checked : f.type === 'number' ? (input.value.trim() === '' ? null : parseFloat(input.value.replace(',', '.'))) : input.value;
            if (f.type === 'number' && (Number.isNaN(values[id]) || values[id] !== null && (values[id] < (f.min ?? 0) || values[id] > (f.max ?? 1000)))) {
                error.textContent = `“${f.label}” phải là số từ ${f.min ?? 0} đến ${f.max ?? 1000}.`;
                input.focus();
                return;
            }
        }
        closeDialog();
        const problem = done?.(values);
        if (problem) { dialog.hidden = false; error.textContent = problem; }
    };
    form.onkeydown = e => { if (e.key === 'Enter' && e.ctrlKey) form.requestSubmit(); };
    dialog.replaceChildren(form);
    dialog.hidden = false;
    (Object.values(inputs)[0]?.[1] ?? bar.lastChild).focus();
    Object.values(inputs)[0]?.[1].select?.();
}

const CM = 72 / 2.54;
const cm = points => Math.round((points || 0) / CM * 100) / 100;
const warn = text => post({ type: 'error', text });

/** Chọn cả từ khi con trỏ đang đứng trong từ. */
function wordOr(r) {
    if (!r.collapsed) return r;
    const s = getSelection();
    s.modify('move', 'backward', 'word');
    s.modify('extend', 'forward', 'word');
    const text = s.toString();
    if (/\s$/.test(text)) for (let i = text.length - text.trimEnd().length; i > 0; i--) s.modify('extend', 'backward', 'character');
    return range();
}

// ---- Chữ: đổi hoa thường, chổi định dạng ----

function changeCase(kind) {
    const before = selectionPath(), nodes = textsIn(wordOr(ready()));
    const upper = c => { const v = c.toLocaleUpperCase('vi'); return v.length === c.length ? v : c; }, lower = c => { const v = c.toLocaleLowerCase('vi'); return v.length === c.length ? v : c; };
    let fresh = true, last = null;
    for (const n of nodes) {
        const p = paraOf(n);
        if (p !== last) [fresh, last] = [true, p];
        let text = '';
        for (const c of n.data) {
            const isLetter = /[\p{L}\p{M}\p{N}]/u.test(c);
            if (kind === 'upper') text += upper(c);
            else if (kind === 'lower') text += lower(c);
            else if (kind === 'toggle') text += c === upper(c) ? lower(c) : upper(c);
            else if (kind === 'title') { text += fresh ? upper(c) : lower(c); fresh = !isLetter; }
            else { text += fresh ? upper(c) : lower(c); if (isLetter) fresh = false; else if (/[.!?…]/.test(c)) fresh = true; }
        }
        if (n.data !== text) n.data = text;
    }
    if (nodes.length) select(nodes[0], 0, nodes.at(-1), nodes.at(-1).length);
    else if (before) select(...follow(before[0]), ...follow(before[1]));
    commit('format');
}

let painter = null;

function togglePainter() {
    if (painter) return stopPainter();
    const r = ready(), p = paraOf(r.startContainer);
    let node = r.startContainer;
    if (!r.collapsed && node.nodeType === 3 && r.startOffset === node.length) node = textsAfter(p, node) ?? node;
    painter = { look: seen(node), para: r.collapsed || parasIn(r).length > 1 ? p.cloneNode(false) : null };
    root.classList.add('painting');
    tell();
}

function stopPainter() {
    painter = null;
    root.classList.remove('painting');
    tell();
}

root.addEventListener('mouseup', () => {
    if (!painter) return;
    setTimeout(() => {
        const { look: way, para: like } = painter ?? {};
        if (!way) return;
        stopPainter();
        const r = wordOr(ready());
        if (like) {
            for (const p of parasIn(r)) {
                const list = [p.dataset.num, p.dataset.lvl];
                if (p.dataset.style !== like.dataset.style) setStyle(p, like.dataset.style);
                for (const name of ['text-align', 'line-height', '--k', 'margin-top', 'margin-bottom', 'margin-left', 'margin-right', 'text-indent']) like.style.getPropertyValue(name) ? p.style.setProperty(name, like.style.getPropertyValue(name)) : p.style.removeProperty(name);
                like.dataset.line ? p.dataset.line = like.dataset.line : delete p.dataset.line;
                if (like.dataset.num) [p.dataset.num, p.dataset.lvl] = [like.dataset.num, like.dataset.lvl ?? 0];
                else if (list[0]) dropList(p);
            }
        }
        r.collapsed ? commit('format') : format('paint', way);
    });
});

// ---- Đoạn: viền, nền, ngắt trang ----

const SIDES = ['top', 'left', 'bottom', 'right'];
const LINES = { solid: 'single', double: 'double', dashed: 'dashed', dotted: 'dotted' };

/** Viền đang có, dạng "top:single:4:000000;…" như C# đọc. Đoạn có thêm "between" (giữa các đoạn liền nhau), ô có thêm hai đường chéo. */
function bordersOf(el) {
    const joined = JOINS.filter(c => el.classList.contains(c));
    el.classList.remove(...joined); // hai lớp này chỉ để hiện, che mất viền thật
    const s = getComputedStyle(el), found = SIDES.map(side => {
        const kind = s.getPropertyValue(`border-${side}-style`), color = hex(s.getPropertyValue(`border-${side}-color`));
        if (!LINES[kind] || !(parseFloat(s.getPropertyValue(`border-${side}-width`)) > 0) || !color || color === 'DCDFE5') return '';
        const width = pt(el.style.getPropertyValue(`border-${side}-width`) || s.getPropertyValue(`border-${side}-width`)) ?? 0.5;
        return `${side}:${lineCode(width, kind, color)}`;
    });
    el.classList.add(...joined);
    const mid = /^([\d.]+)pt (\w+) #(\w{6})$/.exec(el.style.getPropertyValue('--mid').trim());
    if (mid && LINES[mid[2]]) found.push(`between:${lineCode(+mid[1], mid[2], mid[3].toUpperCase())}`);
    if (el.dataset.dg) found.push(el.dataset.dg);
    return found.filter(Boolean).join(';');
}

const JOINS = ['bt', 'bb'];
const lineCode = (width, kind, color) => `${LINES[kind]}:${Math.max(4, Math.round(width * 8 / (kind === 'double' ? 3 : 1)))}:${color}`;
const hasLine = (el, side) => bordersOf(el).split(';').some(l => l.startsWith(side + ':'));

let pen = { kind: 'solid', width: 0.5, color: '000000' }; // nét đang dùng, đổi trong hộp Viền và tô nền
const penCss = () => `${pen.kind === 'double' ? Math.max(2.25, pen.width * 3) : pen.width}pt ${pen.kind} #${pen.color}`;

function setBorder(p, side, line = '0.75pt solid #000000') {
    if (side === 'none') { SIDES.forEach(s => p.style.setProperty(`border-${s}`, 'none')); p.style.removeProperty('--mid'); }
    else if (side === 'box') SIDES.forEach(s => p.style.setProperty(`border-${s}`, line));
    else if (side === 'between') line === 'none' ? p.style.removeProperty('--mid') : p.style.setProperty('--mid', line);
    else p.style.setProperty(`border-${side}`, line);
    p.dataset.bd = bordersOf(p);
    p.style.padding = p.dataset.bd ? '1pt 4pt' : '';
}

/** Các đoạn liền nhau có viền giống hệt thì Word gộp chung một khung; ở đây cũng hiện như vậy. */
function joinBorders() {
    const all = [...root.querySelectorAll('p[style*="border"], p[style*="--mid"], p.bt, p.bb')], keys = new Map();
    for (const p of all) { const b = bordersOf(p); if (b) keys.set(p, [b, p.style.marginLeft, p.style.marginRight, p.style.textIndent].join('|')); }
    const same = (p, q) => !!p && !!q && keys.has(p) && keys.get(p) === keys.get(q);
    for (const p of all) {
        const next = p.nextElementSibling, up = same(p, p.previousElementSibling), down = same(p, next);
        if (p.classList.contains('bt') !== up) p.classList.toggle('bt', up);
        if (p.classList.contains('bb') !== down) p.classList.toggle('bb', down);
        if (!p.className) p.removeAttribute('class');
        const gap = down ? Math.max(pt(p.style.marginBottom || '0') ?? 0, pt(next.style.marginTop || '0') ?? 0) + 1 + 'pt' : '';
        if (p.style.getPropertyValue('--gap') !== gap) gap ? p.style.setProperty('--gap', gap) : p.style.removeProperty('--gap');
    }
}

/** Kẻ viền như nút Viền của Word: con trỏ trong bảng thì kẻ các ô, ngoài bảng thì kẻ các đoạn. Bấm lại loại đang có thì bỏ. */
function drawBorders(kind, isFixed = false) {
    if (cellsIn(ready()).length) return cellBorder(kind, isFixed);
    if (kind === 'insideV' || kind === 'tl2br' || kind === 'tr2bl') return warn('Loại viền này chỉ dùng trong bảng.');
    const ps = parasIn(ready()), sides = kind === 'all' ? [...SIDES, 'between'] : kind === 'outside' ? SIDES : kind === 'inside' || kind === 'insideH' ? ['between'] : [kind];
    if (sides[0] === 'between' && ps.length < 2) return warn('Hãy chọn từ hai đoạn trở lên, hoặc đặt con trỏ trong bảng.');
    const isOn = !isFixed && kind !== 'all' && kind !== 'none' && ps.every(p => sides.every(s => hasLine(p, s)));
    for (const p of ps) sides.forEach(s => setBorder(p, s, isOn ? 'none' : penCss()));
    commit('format');
}

function borderDialog() {
    const cells = cellsIn(ready()), first = cells[0] ?? parasIn(ready())[0], fill = hex(getComputedStyle(first).backgroundColor);
    ask('Viền và tô nền', [
        { id: 'kind', label: 'Kẻ viền', type: 'select', value: 'outside', options: [['', 'Giữ nguyên'], ['none', 'Không viền'], ['outside', 'Bao ngoài'], ['all', 'Tất cả'], ['inside', 'Bên trong'], ['top', 'Trên'], ['bottom', 'Dưới'], ['left', 'Trái'], ['right', 'Phải'], ...(cells.length ? [['insideH', 'Trong, ngang'], ['insideV', 'Trong, dọc'], ['tl2br', 'Chéo xuống'], ['tr2bl', 'Chéo lên']] : [])] },
        { id: 'line', label: 'Kiểu nét', type: 'select', value: pen.kind, options: [['solid', 'Nét liền'], ['double', 'Nét đôi'], ['dashed', 'Nét đứt'], ['dotted', 'Nét chấm']] },
        { id: 'width', label: 'Độ dày', type: 'select', value: String(pen.width), options: [0.5, 0.75, 1, 1.5, 2.25, 3, 4.5, 6].map(w => [String(w), String(w).replace('.', ',') + ' pt']) },
        { id: 'color', label: 'Màu viền', type: 'color', value: '#' + pen.color },
        { id: 'fill', label: 'Tô nền', type: 'check', value: !!fill }, { id: 'back', label: 'Màu nền', type: 'color', value: '#' + (fill || 'FFF2CC') },
        { type: 'info', label: `Áp dụng cho ${cells.length ? 'các ô đang chọn' : 'các đoạn đang chọn'}. Kiểu nét này được giữ cho những lần kẻ viền sau.` },
    ], v => {
        pen = { kind: v.line, width: +v.width, color: v.color.slice(1).toUpperCase() };
        asOne(() => {
            if (v.kind) drawBorders(v.kind, true);
            const back = v.fill ? v.back.slice(1).toUpperCase() : '';
            if (back !== fill) cellsIn(ready()).length ? cellShade(back || null) : paragraphs(p => setShade(p, back || null));
        });
    });
}

function setShade(p, color) {
    p.dataset.sh = color ?? '';
    p.style.backgroundColor = color ? '#' + color : 'transparent';
}

/** p: sang trang trước đoạn, k: đi liền đoạn sau, l: không cắt đoạn. */
function setFlag(p, flag, on) {
    const now = new Set(p.dataset.fl ?? '');
    on ? now.add(flag) : now.delete(flag);
    p.dataset.fl = ['p', 'k', 'l'].filter(f => now.has(f)).join('');
    p.style.breakBefore = now.has('p') ? 'column' : '';
    p.style.breakAfter = now.has('k') ? 'avoid' : '';
    p.style.breakInside = now.has('l') ? 'avoid' : '';
}

function paragraphDialog() {
    const p = parasIn(ready())[0], s = getComputedStyle(p), first = pt(s.textIndent), code = p.dataset.line ?? '';
    const k = +(s.getPropertyValue('--k') || 1);
    ask('Đoạn văn', [
        { id: 'align', label: 'Căn lề', type: 'select', value: s.textAlign === 'start' ? 'left' : s.textAlign, options: [['left', 'Trái'], ['center', 'Giữa'], ['right', 'Phải'], ['justify', 'Đều hai bên']] },
        ...(p.dataset.num ? [] : [
            { id: 'left', label: 'Thụt cả đoạn từ lề trái', type: 'number', value: cm(pt(s.marginLeft)), unit: 'cm', max: 30 },
            { id: 'right', label: 'Thụt từ lề phải', type: 'number', value: cm(pt(s.marginRight)), unit: 'cm', max: 30 },
            { id: 'kind', label: 'Dòng đầu', type: 'select', value: first > 0 ? 'first' : first < 0 ? 'hang' : '', options: [['', 'Như các dòng khác'], ['first', 'Thụt vào'], ['hang', 'Nhô ra (thụt các dòng sau)']] },
            { id: 'by', label: 'Khoảng thụt dòng đầu', type: 'number', value: cm(Math.abs(first)) || 1.27, unit: 'cm', max: 30 },
        ]),
        { id: 'before', label: 'Cách đoạn trước', type: 'number', value: pt(s.marginTop), unit: 'pt' },
        { id: 'after', label: 'Cách đoạn sau', type: 'number', value: pt(s.marginBottom), unit: 'pt' },
        { id: 'rule', label: 'Giãn dòng', type: 'select', value: code[0] === 'e' ? 'e' : code[0] === 'l' ? 'l' : 'a', options: [['a', 'Theo số dòng'], ['l', 'Ít nhất (pt)'], ['e', 'Đúng bằng (pt)']] },
        { id: 'line', label: 'Số dòng hoặc số pt', type: 'number', value: /^[el]/.test(code) ? code.slice(1) / 20 : Math.round(k * 100) / 100, min: 0.1, max: 500 },
        { id: 'p', label: 'Bắt đầu ở trang mới', type: 'check', value: p.dataset.fl?.includes('p') },
        { id: 'k', label: 'Luôn cùng trang với đoạn sau', type: 'check', value: p.dataset.fl?.includes('k') },
        { id: 'l', label: 'Không cắt đoạn sang hai trang', type: 'check', value: p.dataset.fl?.includes('l') },
    ], v => paragraphs(q => {
        q.style.textAlign = v.align;
        if (v.left !== undefined && !q.dataset.num) {
            q.style.marginLeft = (v.left ?? 0) * CM + 'pt';
            q.style.marginRight = (v.right ?? 0) * CM + 'pt';
            q.style.textIndent = (v.kind ? (v.kind === 'hang' ? -1 : 1) * (v.by ?? 0) * CM : 0) + 'pt';
        }
        q.style.marginTop = (v.before ?? 0) + 'pt';
        q.style.marginBottom = (v.after ?? 0) + 'pt';
        if (v.line) setLine(q, v.rule + Math.round(v.line * (v.rule === 'a' ? 240 : 20)));
        for (const f of ['p', 'k', 'l']) if (v[f] !== !!q.dataset.fl?.includes(f)) setFlag(q, f, v[f]);
    }));
}

function sort() {
    const r = ready(), cell = cellOf(r.startContainer);
    ask('Sắp xếp', [
        { id: 'way', label: 'Thứ tự', type: 'select', value: 'up', options: [['up', 'Tăng dần (A đến Z, nhỏ đến lớn)'], ['down', 'Giảm dần (Z đến A, lớn đến nhỏ)']] },
        ...(cell ? [{ id: 'head', label: 'Hàng đầu là tiêu đề, giữ nguyên', type: 'check', value: true }] : []),
    ], v => {
        const order = new Intl.Collator('vi', { numeric: true }), sign = v.way === 'up' ? 1 : -1;
        const arrange = (items, key) => {
            const from = items[0].previousSibling, box = items[0].parentNode;
            const sorted = items.map(i => [i, key(i)]).sort((a, b) => sign * order.compare(a[1], b[1])).map(([i]) => i);
            sorted.forEach(i => i.remove());
            from ? from.after(...sorted) : box.prepend(...sorted);
        };
        if (cell) {
            const table = cell.closest('table'), rows = rowsOf(table).slice(v.head ? 1 : 0), column = startsOf(cell.parentNode).get(cell);
            if (table.querySelector('td[data-vm]')) return 'Bảng có ô gộp dọc nên không sắp xếp được.';
            if (rows.length < 2) return 'Bảng cần có ít nhất hai hàng để sắp xếp.';
            arrange(rows, tr => { const map = startsOf(tr); return cellsOf(tr).find(c => map.get(c) <= column && map.get(c) + spanOf(c) > column)?.textContent.replaceAll(ZW, '').trim() ?? ''; });
        } else {
            const all = parasIn(range() ?? r);
            if (all.length < 2 || all.some((p, i) => i && p.previousElementSibling !== all[i - 1])) return 'Hãy chọn từ hai đoạn liền nhau trở lên.';
            arrange(all, p => p.textContent.replaceAll(ZW, '').trim());
        }
        commit('sort');
    }, 'Sắp xếp');
}

// ---- Danh sách kiểu khác ----

/** @param value { fmt, text } cho cấp đầu, hoặc 'legal' là 1, 1.1, 1.1.1 */
function listAs(value) {
    const id = newList(value.fmt === 'bullet' ? 'bullet' : 'number'), levels = nums[id].lv;
    if (value === 'legal') levels.forEach((l, i) => Object.assign(l, { fmt: 'decimal', text: Array.from({ length: i + 1 }, (_, n) => `%${n + 1}`).join('.') + (i ? '' : '.'), left: 18 + 21 * i, hang: 18 + 6 * i }));
    else Object.assign(levels[0], value);
    paragraphs(p => {
        const level = p.dataset.lvl || 0;
        dropList(p);
        [p.dataset.num, p.dataset.lvl] = [id, level];
    });
}

function restartList(start) {
    const p = paraOf(ready().startContainer), old = p?.dataset.num, level = +p?.dataset.lvl || 0;
    if (!old || kindOf(p) !== 'number') return warn('Hãy đặt con trỏ vào một dòng có đánh số.');
    const id = newList('number');
    nums[id].lv = nums[old].lv.map((l, i) => ({ ...l, over: undefined, start: i === level ? start : 1 }));
    let on = false;
    for (const q of root.querySelectorAll('p[data-num]')) {
        on ||= q === p;
        if (on && q.dataset.num === old) q.dataset.num = id;
    }
    commit('format');
}

// ---- Liên kết ----

const linkOf = node => up(node, n => n.nodeName === 'A');

function address(text) {
    text = text.trim();
    if (!text || /\s/.test(text)) return null;
    if (/^#\S+$/.test(text)) return markOf(text.slice(1)) ? text : null; // thẻ đánh dấu trong tài liệu
    if (/^(https?|mailto|tel):/i.test(text)) return text;
    if (/^[a-z][a-z0-9+.-]*:/i.test(text) && !/^[^/]+:\d+(\/|$)/.test(text)) return null;
    return (/^[^/]+@[^/]+$/.test(text) ? 'mailto:' : 'https://') + text;
}

function makeLink(url) {
    const a = document.createElement('a');
    a.dataset.u = a.title = url;
    return a;
}

function linkDialog() {
    const r = ready(), old = linkOf(r.startContainer), chosen = r.collapsed ? '' : r.toString().replaceAll(ZW, '');
    ask(old ? 'Sửa liên kết' : 'Chèn liên kết', [
        { id: 'url', label: 'Địa chỉ web hoặc email', type: 'text', value: old?.title || (/^(https?:|www\.)\S+$/.test(chosen) ? chosen : ''), hint: 'https://…' },
        ...(old || chosen ? [] : [{ id: 'text', label: 'Chữ hiện ra', type: 'text', hint: 'Bỏ trống thì hiện địa chỉ' }]),
    ], v => {
        const url = address(v.url);
        if (!url) return 'Địa chỉ chưa đúng.';
        setLink(url, v.text);
    });
}

function setLink(url, text) {
    const r = ready(), old = linkOf(r.startContainer);
    if (old) {
        const a = makeLink(url);
        a.append(...old.childNodes);
        old.replaceWith(a);
        caretAt(a, true);
    } else if (r.collapsed) {
        const a = makeLink(url), span = a.appendChild(document.createElement('span'));
        span.textContent = text || url.replace(/^mailto:/, '');
        const outer = up(r.startContainer, isInline);
        insertInline(a);
        if (outer) { // đang đứng trong một mảnh chữ: liên kết phải nằm ngoài mảnh đó
            isolate(a);
            let top = a;
            while (isInline(top.parentNode)) top = top.parentNode;
            const like = a.parentNode.cloneNode(false);
            like.textContent = span.textContent;
            a.replaceChildren(like);
            top.replaceWith(a);
        }
        const inner = a.firstChild;
        applyTo(inner, 'c', '0563C1');
        applyTo(inner, 'u', true);
        const end = document.createTextNode(ZW), run = outer?.cloneNode(false); // gõ tiếp thì như chữ đứng trước liên kết
        run?.append(end);
        a.after(run ?? end);
        select(end, 1);
    } else {
        const nodes = textsIn(r).filter(n => !linkOf(n));
        let a = null;
        for (const n of nodes) {
            const inner = isolate(n);
            applyTo(inner, 'c', '0563C1');
            applyTo(inner, 'u', true);
            let top = inner;
            while (isInline(top.parentNode)) top = top.parentNode;
            if (a && a.nextSibling === top) a.append(top);
            else { a = makeLink(url); top.before(a); a.append(top); }
        }
        if (nodes.length) select(nodes[0], 0, nodes.at(-1), nodes.at(-1).length);
    }
    commit('link');
}

function unlink() {
    const r = ready();
    const all = [...root.querySelectorAll('a')].filter(a => r.intersectsNode(a) && !a.closest('.kb'));
    for (const a of all) {
        for (const s of a.querySelectorAll('span')) {
            if (s.dataset.c && !s.style.color) { applyTo(s, 'c', '000000'); applyTo(s, 'u', false); } // màu xanh nằm trong kiểu Hyperlink của file
            if (hex(s.style.color) === '0563C1') { s.style.removeProperty('color'); s.style.removeProperty('text-decoration-line'); }
        }
        a.replaceWith(...a.childNodes);
    }
    if (all.length) commit('link');
}

root.addEventListener('click', e => {
    const a = e.target.closest?.('a');
    if (a && e.ctrlKey && a.title) { e.preventDefault(); followLink(a.title); }
    const entry = e.target.closest?.('.toc p[data-at]');
    if (entry) {
        const to = headings()[+entry.dataset.at];
        if (to) { caretAt(to); to.scrollIntoView({ block: 'center' }); }
    }
});

// ---- Chèn: ký hiệu, ngày giờ, đường kẻ, cước chú ----

const SYMBOLS = '• – — … “ ” ‘ ’ « » © ® ™ § ¶ † ‡ ° ′ ″ № % ‰ ± × ÷ ≠ ≈ ≤ ≥ < > ∞ √ ∑ ∏ ∫ ∂ ∆ π Ω µ α β γ δ ε θ λ σ φ ω ½ ¼ ¾ ⅓ ⅔ ¹ ² ³ ⁴ ₁ ₂ ₃ ← ↑ → ↓ ↔ ⇒ ⇔ ∈ ∉ ∪ ∩ ⊂ ∅ ∀ ∃ ₫ € $ £ ¥ ¢ ☐ ☑ ☒ ✓ ✗ ★ ☆ ● ○ ■ □ ▲ ▼ ► ◄ ♥ ♦ ♣ ♠ ☎ ✉ ✂ ☺'.split(' ');

function insertText(text) {
    erase();
    ready();
    document.execCommand('insertText', false, text);
}

function symbolDialog() {
    ask('Chèn ký hiệu', []);
    const box = document.createElement('div');
    box.className = 'symbols';
    for (const c of SYMBOLS) {
        const b = document.createElement('button');
        [b.type, b.textContent] = ['button', c];
        b.onmousedown = e => e.preventDefault();
        b.onclick = () => { refocus(); insertText(c); };
        box.append(b);
    }
    dialog.querySelector('.error').before(box);
}

function dateDialog() {
    const d = new Date(), two = n => String(n).padStart(2, '0'), day = two(d.getDate()), month = two(d.getMonth() + 1);
    const forms = [`${day}/${month}/${d.getFullYear()}`, `ngày ${day} tháng ${month} năm ${d.getFullYear()}`, `${d.toLocaleDateString('vi-VN', { weekday: 'long' })}, ${day}/${month}/${d.getFullYear()}`, `${day}-${month}-${d.getFullYear()}`, `${day}/${month}/${d.getFullYear()} ${two(d.getHours())}:${two(d.getMinutes())}`, `${two(d.getHours())}:${two(d.getMinutes())}`];
    ask('Chèn ngày giờ', [{ id: 'text', label: 'Kiểu', type: 'select', value: forms[0], options: forms.map(f => [f, f]) }], v => insertText(v.text), 'Chèn');
}

function insertRule() {
    const r = ready(), p = paraOf(r.startContainer), line = newPara();
    setBorderOn(line, p);
    if (line.nextElementSibling?.nodeName !== 'P') line.after(newPara());
    caretAt(line.nextElementSibling);
    commit('insert');
}

function setBorderOn(line, p) {
    isBlank(p) && !('sect' in p.dataset) ? p.replaceWith(line) : p.after(line);
    setBorder(line, 'bottom');
}

function insertBlank() {
    insertBreak();
    insertBreak();
}

function footnoteDialog(old) {
    if (old?.dataset.k) return ask('Cước chú cuối trang', [{ type: 'info', label: old.title || 'Cước chú này có sẵn trong file, chỉ xem được.' }]);
    ask('Cước chú cuối trang', [{ id: 'text', label: 'Nội dung cước chú', type: 'area', value: old?.dataset.f }], v => {
        if (!v.text.trim()) return 'Hãy gõ nội dung cước chú.';
        addFootnote(v.text.trim(), old);
    });
}

function addFootnote(text, old) {
    const mark = old ?? document.createElement('span');
    mark.className = 'k fn';
    mark.contentEditable = 'false';
    mark.dataset.f = mark.title = text;
    if (!old) {
        const r = ready();
        if (!r.collapsed) select(r.endContainer, r.endOffset);
        insertInline(mark);
        const end = document.createTextNode(ZW);
        mark.after(end);
        select(end, 1);
    }
    commit('insert');
}

root.addEventListener('dblclick', e => { const mark = e.target.closest?.('.fn'); if (mark && !mark.closest('.kb')) footnoteDialog(mark); });

// ---- Mục lục, khung tiêu đề ----

const levelOfHeading = p => styles[p.dataset.style]?.heading ?? 0;
const headings = () => [...root.querySelectorAll('p')].filter(p => !p.closest('.kb') && levelOfHeading(p) && p.textContent.replaceAll(ZW, '').trim());
const titleOf = p => {
    const copy = p.cloneNode(true);
    copy.querySelectorAll('.k, .z').forEach(k => k.remove());
    return ((p.dataset.marker ?? '') + copy.textContent.replaceAll(ZW, '')).replace(/\s+/g, ' ').trim();
};

function pageOf(el) {
    const box = el.getClientRects()[0] ?? el.getBoundingClientRect(), top = stage.getBoundingClientRect().top;
    return Math.min(pages, Math.max(1, Math.floor((box.top - top) / zoom / (page.h * PX + GAP)) + 1));
}

function fillToc(box) {
    const title = document.createElement('p');
    title.className = 'tt';
    title.textContent = 'Mục lục';
    box.replaceChildren(title, ...headings().flatMap((h, i) => {
        const level = levelOfHeading(h);
        if (level > 3) return [];
        const p = document.createElement('p');
        [p.dataset.at, p.dataset.level] = [i, level];
        p.style.paddingLeft = (level - 1) * 11 + 'pt';
        for (const [cls, text] of [['a', titleOf(h)], ['dots', ''], ['n', String(pageOf(h))]]) {
            const s = document.createElement('span');
            [s.className, s.textContent] = [cls, text];
            p.append(s);
        }
        return [p];
    }));
}

function toc() {
    if (!headings().length) return warn('Chưa có tiêu đề nào. Hãy đặt kiểu “Đầu đề 1, 2, 3” cho các đầu mục trước.');
    const old = [...root.querySelectorAll('.kb.toc, .kb[data-old="toc"]')];
    const fresh = () => {
        const box = document.createElement('div');
        box.className = 'kb toc';
        box.dataset.toc = '';
        box.contentEditable = 'false';
        return box;
    };
    const boxes = old.length ? old.map(o => { const b = fresh(); o.replaceWith(b); return b; }) : [fresh()];
    if (!old.length) {
        let at = ready().startContainer;
        while (at.parentNode !== root) at = at.parentNode;
        isBlank(at) && at.nodeName === 'P' && at.nextElementSibling ? at.replaceWith(boxes[0]) : at.before(boxes[0]);
    }
    boxes.forEach(fillToc);
    layout();
    boxes.forEach(fillToc); // mục lục vừa chiếm chỗ nên số trang đã dời
    if (boxes[0].nextElementSibling?.nodeName !== 'P') boxes[0].after(newPara());
    caretAt(boxes[0].nextElementSibling);
    commit('toc');
}

const nav = $('nav'), talk = $('talk');

function showNav() {
    if (nav.hidden) return;
    const all = headings();
    nav.lastElementChild.replaceChildren(...all.map(h => {
        const b = document.createElement('button');
        [b.type, b.textContent, b.title] = ['button', titleOf(h), titleOf(h)];
        b.style.paddingLeft = 10 + (levelOfHeading(h) - 1) * 14 + 'px';
        b.onclick = () => { root.focus({ preventScroll: true }); caretAt(h); h.scrollIntoView({ block: 'center' }); };
        return b;
    }));
    if (!all.length) nav.lastElementChild.textContent = 'Chưa có tiêu đề. Đặt kiểu “Đầu đề 1, 2, 3” cho các đầu mục thì chúng hiện ở đây.';
}

function togglePane(pane) {
    const other = pane === talk ? proof : pane === proof ? talk : null; // hai khung cùng nằm bên phải
    if (other && !other.hidden) togglePane(other);
    pane.hidden = !pane.hidden;
    document.body.classList.toggle(pane.id, !pane.hidden);
    pane === nav ? showNav() : pane === talk ? showTalk() : showProof();
    layout();
    tell();
}

// ---- Chú thích ----

let comments = {}, known = [], author = '';
let notes = '{}'; // comments dạng chữ, để mỗi bước hoàn tác nhớ được

const marksOf = id => [...root.querySelectorAll('.z[data-cm]')].filter(m => m.dataset.cm === id);

function commentDialog(id) {
    if (!id && ready().collapsed) wordOr(range());
    ask(id ? 'Sửa chú thích' : 'Thêm chú thích', [{ id: 'text', label: 'Nội dung', type: 'area', value: id && comments[id].text }], v => {
        if (!v.text.trim()) return 'Hãy gõ nội dung chú thích.';
        addComment(v.text.trim(), id);
    });
}

function addComment(text, id) {
    if (id) {
        comments[id] = { ...comments[id], text, edited: true };
    } else {
        const r = ready().cloneRange(), end = r.cloneRange();
        id = `n${++serial}`;
        comments[id] = { author, date: new Date().toISOString(), text };
        const mark = cls => { const m = document.createElement('span'); m.className = 'z ' + cls; m.dataset.cm = id; return m; };
        end.collapse(false);
        end.insertNode(mark('ce'));
        r.collapse(true);
        r.insertNode(mark('cs'));
        if (talk.hidden) togglePane(talk);
    }
    notes = JSON.stringify(comments);
    commit('comment');
    showTalk();
}

function dropComment(id) {
    marksOf(id).forEach(m => m.remove());
    commit('comment');
    showTalk();
}

function spanOfComment(id) {
    const marks = marksOf(id), a = marks.find(m => m.classList.contains('cs')), b = marks.find(m => m.classList.contains('ce'));
    if (!a || !b) return null;
    const r = document.createRange();
    r.setStartAfter(a);
    r.setEndBefore(b);
    return r;
}

function showTalk() {
    const ids = [...new Set([...root.querySelectorAll('.z[data-cm]')].map(m => m.dataset.cm))].filter(id => comments[id]);
    CSS.highlights?.set('comment', new Highlight(...ids.map(spanOfComment).filter(Boolean)));
    if (talk.hidden) return;
    talk.lastElementChild.replaceChildren(...ids.map(id => {
        const c = comments[id], card = document.createElement('div'), who = document.createElement('b'), when = document.createElement('small'), text = document.createElement('p'), bar = document.createElement('div');
        who.textContent = c.author || 'Không rõ';
        when.textContent = c.date ? new Date(c.date).toLocaleString('vi-VN', { dateStyle: 'short', timeStyle: 'short' }) : '';
        text.textContent = c.text;
        for (const [name, act] of [['Sửa', () => commentDialog(id)], ['Xoá', () => dropComment(id)]]) {
            const b = document.createElement('button');
            [b.type, b.textContent] = ['button', name];
            b.onclick = e => { e.stopPropagation(); act(); };
            bar.append(b);
        }
        card.append(who, when, text, bar);
        card.onclick = () => { const r = spanOfComment(id); if (r) { select(r.startContainer, r.startOffset, r.endContainer, r.endOffset); (r.startContainer.nodeType === 1 ? r.startContainer : r.startContainer.parentElement).scrollIntoView({ block: 'center' }); } };
        return card;
    }));
    if (!ids.length) talk.lastElementChild.textContent = 'Chưa có chú thích. Chọn một đoạn chữ rồi bấm “Chú thích mới”.';
}

nav.querySelector('button').onclick = () => togglePane(nav);
talk.querySelector('button').onclick = () => togglePane(talk);

// ---- Trang giấy: khổ, lề, đầu trang, chân trang ----

const PAPERS = { A4: [595.3, 841.9], A3: [841.9, 1190.55], A5: [419.55, 595.3], Letter: [612, 792], Legal: [612, 1008], B5: [498.9, 708.65] };
const MARGINS = { normal: [2.54, 2.54, 2.54, 2.54], narrow: [1.27, 1.27, 1.27, 1.27], wide: [2.54, 5.08, 2.54, 5.08], office: [2, 2, 2, 3] };

function change(values) {
    setup = { ...setup, ...values, page: { ...setup.page, ...values.page } };
    if (room() < 40 || page.h - page.top - page.bottom < 60) { warn('Lề quá rộng so với khổ giấy.'); setup = JSON.parse(history[at].doc); }
    useSetup();
    commit('page');
}

function useSetup() {
    page = setup.page;
    setPage();
    sheets.replaceChildren();
    layout();
}

function paper(name) {
    const [w, h] = PAPERS[name], wide = page.w > page.h;
    change({ page: wide ? { w: h, h: w } : { w, h } });
}

function orient(wide) {
    if (wide !== page.w > page.h) change({ page: { w: page.h, h: page.w, top: page.left, bottom: page.right, left: page.bottom, right: page.top } });
}

function margins(name) {
    const [top, right, bottom, left] = MARGINS[name].map(v => Math.round(v * CM * 100) / 100);
    change({ page: { top, right, bottom, left } });
}

function pageDialog() {
    const now = Object.keys(PAPERS).find(k => PAPERS[k].every(v => Math.abs(v - page.w) < 2 || Math.abs(v - page.h) < 2)) ?? '';
    ask('Thiết lập trang', [
        { id: 'paper', label: 'Khổ giấy', type: 'select', value: now, options: [['', 'Khổ khác'], ...Object.entries(PAPERS).map(([k, v]) => [k, `${k} (${cm(v[0])} × ${cm(v[1])} cm)`])] },
        { id: 'w', label: 'Rộng (cho khổ khác)', type: 'number', value: cm(page.w), unit: 'cm', min: 3, max: 55 },
        { id: 'h', label: 'Cao (cho khổ khác)', type: 'number', value: cm(page.h), unit: 'cm', min: 3, max: 55 },
        { id: 'wide', label: 'Hướng giấy', type: 'select', value: page.w > page.h ? '1' : '', options: [['', 'Dọc'], ['1', 'Ngang']] },
        ...[['top', 'Lề trên'], ['bottom', 'Lề dưới'], ['left', 'Lề trái'], ['right', 'Lề phải']].map(([id, label]) => ({ id, label, type: 'number', value: cm(page[id]), unit: 'cm', max: 10 })),
        { id: 'cols', label: 'Số cột', type: 'select', value: String(setup.cols), options: [['1', '1'], ['2', '2'], ['3', '3']] },
    ], v => {
        let [w, h] = v.paper ? PAPERS[v.paper] : [v.w * CM, v.h * CM];
        if (!!v.wide !== w > h) [w, h] = [h, w];
        const next = { w, h };
        for (const side of ['top', 'right', 'bottom', 'left']) next[side] = (v[side] ?? 0) * CM;
        if (w - next.left - next.right < 40 || h - next.top - next.bottom < 60) return 'Lề quá rộng so với khổ giấy.';
        change({ page: next, cols: +v.cols });
    });
}

const ALIGNS = [['left', 'Trái'], ['center', 'Giữa'], ['right', 'Phải']];

function headerDialog(first = 'head') {
    const fields = [
        { id: 'head', label: 'Đầu trang', type: 'area', rows: 2, value: setup.head },
        { id: 'headAlign', label: 'Căn đầu trang', type: 'select', value: setup.headAlign, options: ALIGNS },
        { id: 'foot', label: 'Chân trang', type: 'area', rows: 2, value: setup.foot },
        { id: 'footAlign', label: 'Căn chân trang', type: 'select', value: setup.footAlign, options: ALIGNS },
        { id: 'first', label: 'Không hiện ở trang đầu tiên', type: 'check', value: setup.first },
        { type: 'info', label: 'Gõ {PAGE} để hiện số trang, {PAGES} để hiện tổng số trang. Áp dụng cho cả tài liệu.' + (setup.rich ? ' Đầu, chân trang sẵn có của file có hình hoặc bảng: sửa chữ ở đây sẽ thay hẳn phần đó.' : '') },
    ];
    ask('Đầu trang và chân trang', fields, change);
    if (first === 'foot') dialog.querySelectorAll('textarea')[1].focus();
}

function pageNumber(value) {
    if (value === 'none') return change({ foot: setup.foot.split('\n').filter(l => !l.includes('{PAGE}')).join('\n'), head: setup.head.split('\n').filter(l => !l.includes('{PAGE}')).join('\n') });
    const [place, align, text] = value, other = setup[place].split('\n').filter(l => l && !l.includes('{PAGE}'));
    change({ [place]: [...other, text].join('\n'), [place + 'Align']: align });
}

function watermarkDialog() {
    ask('Hình mờ', [{ id: 'mark', label: 'Chữ in mờ sau nội dung mỗi trang', type: 'text', value: setup.mark, hint: 'Ví dụ: BẢN NHÁP. Bỏ trống là không có' }], v => change({ mark: v.mark.trim().slice(0, 60) }));
}

function showText(text, number) {
    return text.replaceAll('{PAGES}', pages).replaceAll('{PAGE}', number);
}

function dress(sheet, i) {
    if (!sheet.firstChild) for (const name of ['h', 'f', 'm', 'b']) sheet.appendChild(document.createElement('div')).className = name;
    const [head, foot, mark, border] = sheet.children, shown = !(setup.first && i === 0);
    const side = { left: page.left * PX + 'px', right: page.right * PX + 'px' };
    const text = (el, value) => { if (el.textContent !== value) el.textContent = value; };
    text(head, shown ? showText(setup.head, i + 1) : '');
    text(foot, shown ? showText(setup.foot, i + 1) : '');
    text(mark, setup.mark);
    Object.assign(head.style, side, { textAlign: setup.headAlign });
    Object.assign(foot.style, side, { textAlign: setup.footAlign });
    mark.style.fontSize = Math.min(110, page.w * 1.15 / Math.max(4, setup.mark.length)) * PX + 'px';
    border.style.border = setup.border ? `${setup.border === 'thick' ? 2.25 : setup.border === 'double' ? 2.25 : 0.75}pt ${setup.border === 'double' ? 'double' : 'solid'} #000` : '';
    sheet.style.background = setup.color ? '#' + setup.color : '';
}

sheets.addEventListener('dblclick', e => {
    const sheet = e.target.closest('#sheets > div');
    if (!sheet) return;
    const box = sheet.getBoundingClientRect(), y = (e.clientY - box.top) / zoom / PX;
    if (y < page.top) headerDialog();
    else if (y > page.h - page.bottom) headerDialog('foot');
});

/** Quy tắc cho lúc in và xuất PDF: để trình duyệt tự chia trang theo khổ giấy thật. */
function printRules() {
    const text = value => '"' + value.replace(/[\\"]/g, '\\$&').replace(/[<>]/g, '').replaceAll('\n', '\\A ').replaceAll('{PAGES}', '" counter(pages) "').replaceAll('{PAGE}', '" counter(page) "') + '"';
    const box = (name, align, value) => value ? `@${name}-${align}{content:${text(value)};white-space:pre;font:10pt Calibri,"Segoe UI",sans-serif}` : '';
    $('print').textContent = `@page{size:${page.w}pt ${page.h}pt;margin:${page.top}pt ${page.right}pt ${page.bottom}pt ${page.left}pt;${box('top', setup.headAlign, setup.head)}${box('bottom', setup.footAlign, setup.foot)}}`
        + (setup.first ? '@page:first{' + ['top', 'bottom'].flatMap(v => ALIGNS.map(([a]) => `@${v}-${a}{content:none}`)).join('') + '}' : '')
        + `@media print{#doc{column-count:${setup.cols}!important;column-gap:36pt!important}${setup.cols === 1 ? '#doc{columns:auto!important}' : ''}${setup.color ? `html,body{background:#${setup.color}!important}` : ''}}`;
    $('mark').textContent = setup.mark;
}

// ---- Bảng: gộp, tách, tô nền, viền ----

function cellsIn(r) {
    const a = cellOf(r.startContainer), b = cellOf(r.endContainer);
    if (!a) return [];
    const table = a.closest('table');
    if (r.collapsed || a === b || b?.closest('table') !== table) return [a];
    const rows = rowsOf(table), [ra, rb] = [rows.indexOf(a.parentNode), rows.indexOf(b.parentNode)];
    const [ca, cb] = [startsOf(a.parentNode).get(a), startsOf(b.parentNode).get(b)], left = Math.min(ca, cb), right = Math.max(ca + spanOf(a), cb + spanOf(b));
    return rows.slice(Math.min(ra, rb), Math.max(ra, rb) + 1).flatMap(tr => { const map = startsOf(tr); return cellsOf(tr).filter(c => map.get(c) < right && map.get(c) + spanOf(c) > left); });
}

function needCells() {
    const cells = cellsIn(ready());
    if (!cells.length) warn('Hãy đặt con trỏ vào trong bảng trước.');
    return cells;
}

function pour(from, to) {
    const old = blocksIn(from).filter(b => b.nodeName !== 'P' || !isBlank(b));
    if (!old.length) return;
    const all = blocksIn(to);
    if (all.length === 1 && all[0].nodeName === 'P' && isBlank(all[0])) all[0].remove();
    to.append(...old);
}

function mergeCells() {
    const cells = needCells();
    if (cells.length < 2) return cells.length && warn('Hãy kéo chọn từ hai ô trở lên rồi bấm Gộp ô.');
    const table = cells[0].closest('table'), rows = [...new Set(cells.map(c => c.parentNode))];
    let [left, right] = [Infinity, 0];
    for (const c of cells) { const at = startsOf(c.parentNode).get(c); left = Math.min(left, at); right = Math.max(right, at + spanOf(c)); }
    const lines = rows.map(tr => { const map = startsOf(tr); return cellsOf(tr).filter(c => map.get(c) < right && map.get(c) + spanOf(c) > left); });
    const isEven = lines.every((line, i) => { const map = startsOf(rows[i]); return line.length && map.get(line[0]) === left && map.get(line.at(-1)) + spanOf(line.at(-1)) === right; });
    const all = rowsOf(table), under = all[all.indexOf(rows.at(-1)) + 1];
    if (!isEven || lines[0].some(c => c.dataset.vm === 'cont') || under && cellsOf(under).some(c => c.dataset.vm === 'cont' && startsOf(under).get(c) >= left && startsOf(under).get(c) < right)) return warn('Các ô đang chọn không thành một hình chữ nhật nên không gộp được.');
    const first = lines[0][0];
    lines.forEach((line, i) => {
        const [head, ...rest] = line;
        for (const c of rest) { pour(c, i ? head : first); c.remove(); }
        setSpan(head, right - left);
        if (i) { pour(head, first); head.replaceChildren(newPara()); }
        lines.length > 1 ? head.dataset.vm = i ? 'cont' : 'restart' : delete head.dataset.vm;
    });
    tidy(first);
    respan(table);
    caretAt(first, true);
    commit('table');
}

function splitCell() {
    const cell = needCells()[0];
    if (!cell) return;
    const table = cell.closest('table'), tr = cell.parentNode, left = startsOf(tr).get(cell), wide = spanOf(cell);
    if (cell.dataset.vm || wide > 1) { // đang là ô gộp: trả về các ô cũ
        const rows = rowsOf(table), from = rows.indexOf(tr), tall = cell.rowSpan || 1;
        for (let i = 0; i < tall; i++) {
            const map = startsOf(rows[from + i]), c = i ? cellsOf(rows[from + i]).find(x => map.get(x) === left) : cell;
            if (!c) continue;
            delete c.dataset.vm;
            for (let n = 1; n < wide; n++) { const more = blankCell(cell); setSpan(more, 1); c.after(more); }
            setSpan(c, 1);
        }
    } else { // ô thường: chia đôi theo chiều ngang
        const group = table.querySelector(':scope > colgroup'), col = group.children[left], half = Math.round(pt(col.style.width) * 5) / 10;
        col.style.width = half + 'pt';
        col.after(col.cloneNode());
        for (const line of rowsOf(table)) {
            if (line === tr) continue;
            const map = startsOf(line), over = cellsOf(line).find(c => map.get(c) <= left && map.get(c) + spanOf(c) > left);
            if (over) setSpan(over, spanOf(over) + 1);
        }
        cell.after(blankCell(cell));
    }
    respan(table);
    caretAt(cell);
    commit('table');
}

function cellShade(color) {
    const cells = needCells();
    for (const c of cells) { c.dataset.fill = color ?? ''; c.style.backgroundColor = color ? '#' + color : 'transparent'; }
    if (cells.length) commit('table');
}

function edge(c, side, line) {
    c.style.setProperty(`border-${side}`, line ?? '1px dashed var(--faint)');
}

const ACROSS = { top: 'bottom', bottom: 'top', left: 'right', right: 'left' };

/** Hai đường chéo của ô, vẽ bằng nền vì trình duyệt không có viền chéo. */
function drawSlants(c) {
    c.style.backgroundImage = (c.dataset.dg ?? '').split(';').filter(Boolean).map(l => {
        const [way, kind, size, color] = l.split(':'), width = Math.max(1, size / 6), dash = kind === 'dotted' ? `${width} ${width * 2}` : kind.startsWith('dash') ? `${width * 4} ${width * 3}` : 'none';
        const ends = way === 'tl2br' ? 'x1="0" y1="0" x2="100" y2="100"' : 'x1="100" y1="0" x2="0" y2="100"';
        return `url("data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%" viewBox="0 0 100 100" preserveAspectRatio="none"><line ${ends} stroke="#${color}" stroke-width="${width}" stroke-dasharray="${dash}" vector-effect="non-scaling-stroke"/></svg>`)}")`;
    }).join(', ');
    c.style.backgroundSize = c.dataset.dg ? '100% 100%' : '';
}

function cellBorder(kind, isFixed = false) {
    const cells = needCells();
    if (!cells.length) return;
    const toggles = !isFixed && kind !== 'all' && kind !== 'none', touched = new Set();
    if (kind === 'tl2br' || kind === 'tr2bl' || kind === 'none') {
        const isOn = toggles && cells.every(c => hasLine(c, kind));
        for (const c of cells) {
            const rest = kind === 'none' ? [] : (c.dataset.dg ?? '').split(';').filter(l => l && !l.startsWith(kind + ':'));
            if (kind !== 'none' && !isOn) rest.push(`${kind}:${lineCode(pen.kind === 'double' ? pen.width * 3 : pen.width, pen.kind, pen.color)}`);
            rest.length ? c.dataset.dg = rest.join(';') : delete c.dataset.dg;
            drawSlants(c);
            touched.add(c);
        }
    }
    if (kind !== 'tl2br' && kind !== 'tr2bl') {
        // Mỗi hàng của ô gộp dọc là một phần tử riêng trong file; own là ô đang hiện ra.
        const rows = [];
        rowsOf(cells[0].closest('table')).forEach((tr, t) => {
            const map = startsOf(tr);
            rows.push(cellsOf(tr).map(c => { const l = map.get(c); return { c, l, r: l + spanOf(c), t, own: c.dataset.vm === 'cont' ? rows[t - 1]?.find(u => u.l === l)?.own ?? c : c }; }));
        });
        const beside = (u, side) => side === 'left' || side === 'right'
            ? rows[u.t].filter(n => side === 'left' ? n.r === u.l : n.l === u.r)
            : (rows[u.t + (side === 'top' ? -1 : 1)] ?? []).filter(n => n.l < u.r && n.r > u.l);
        const chosen = rows.flat().filter(u => cells.includes(u.own)), inside = new Set(chosen), edges = [];
        for (const u of chosen) for (const side of SIDES) {
            const near = beside(u, side), isIn = near.some(n => inside.has(n)), isFlat = side === 'top' || side === 'bottom';
            if (near.some(n => n.own === u.own)) continue; // vạch nằm trong ô gộp
            if (kind === 'all' || kind === 'none' || (kind === 'outside' || kind === side) && !isIn || isIn && (kind === 'inside' || kind === (isFlat ? 'insideH' : 'insideV'))) edges.push([u, side, near]);
        }
        if (!edges.length) return warn('Hãy kéo chọn từ hai ô trở lên để kẻ viền bên trong.');
        const line = kind === 'none' || toggles && edges.every(([u, side]) => hasLine(u.own, side)) ? null : penCss();
        // Mép chung thuộc về cả hai ô: ô bên cạnh phải đổi theo thì viền mới thật sự có hoặc mất.
        const paint = (u, side) => { for (const c of [u.c, u.own]) { edge(c, side, line); touched.add(c); } };
        for (const [u, side, near] of edges) { paint(u, side); near.forEach(n => paint(n, ACROSS[side])); }
    }
    touched.forEach(c => c.dataset.bd = bordersOf(c));
    commit('table');
}

function cellAlign(place) {
    const cells = needCells();
    for (const c of cells) { c.dataset.va = place; c.style.verticalAlign = place === 'center' ? 'middle' : place; }
    if (cells.length) commit('table');
}

function evenColumns() {
    const table = needCells()[0]?.closest('table');
    if (!table) return;
    const cols = [...table.querySelectorAll(':scope > colgroup > col')], each = cols.reduce((s, c) => s + pt(c.style.width), 0) / cols.length;
    cols.forEach(c => c.style.width = Math.round(each * 10) / 10 + 'pt');
    table.dataset.gw = '';
    fit(table);
    commit('table');
}

function headRow() {
    const tr = needCells()[0]?.parentNode;
    if (!tr) return;
    const rows = rowsOf(tr.closest('table')), on = !(rows[0].dataset.head === '1');
    rows[0].dataset.head = on ? '1' : '';
    commit('table');
    post({ type: 'info', text: on ? 'Hàng đầu sẽ lặp lại ở mỗi trang khi mở bằng Word.' : 'Đã bỏ lặp lại hàng đầu.' });
}

function tableDialog() {
    const cells = needCells(), cell = cells[0];
    if (!cell) return;
    const table = cell.closest('table'), tr = cell.parentNode, cols = [...table.querySelectorAll(':scope > colgroup > col')], at = startsOf(tr).get(cell);
    ask('Thuộc tính bảng', [
        { id: 'width', label: 'Bề rộng cột đang đứng', type: 'number', value: cm(pt(cols[at].style.width)), unit: 'cm', min: 0.3, max: 40 },
        { id: 'height', label: 'Chiều cao hàng, ít nhất', type: 'number', value: cm(pt(tr.style.height)), unit: 'cm', max: 25 },
        { id: 'align', label: 'Vị trí bảng trên trang', type: 'select', value: table.dataset.al ?? (/auto/.test(table.style.marginLeft) ? /auto/.test(table.style.marginRight) ? 'center' : 'right' : 'left'), options: ALIGNS },
    ], v => {
        if (Math.abs(v.width - cm(pt(cols[at].style.width))) > 0.005) { cols[at].style.width = Math.round(v.width * CM * 10) / 10 + 'pt'; table.dataset.gw = ''; fit(table); }
        if (Math.abs((v.height ?? 0) - cm(pt(tr.style.height))) > 0.005) for (const line of new Set(cells.map(c => c.parentNode))) { line.dataset.rh = Math.round((v.height ?? 0) * CM * 10) / 10; line.style.height = v.height ? line.dataset.rh + 'pt' : ''; }
        alignTable(table, v.align);
        commit('table');
    });
}

function alignTable(table, align) {
    table.dataset.al = align;
    table.style.margin = align === 'center' ? '0 auto' : align === 'right' ? '0 0 0 auto' : '0 0 0 -5.4pt';
}

/** Vài mẫu bảng: tô thẳng vào ô, nên mở bằng Word vẫn đúng như ở đây. */
function tableLook(name) {
    const table = needCells()[0]?.closest('table');
    if (!table) return;
    const rows = rowsOf(table), line = name === 'plain' ? null : name === 'grid' ? '0.5pt solid #000000' : '0.5pt solid #8EAADB';
    rows.forEach((tr, i) => {
        for (const c of cellsOf(tr)) {
            for (const side of SIDES) edge(c, side, name === 'lines' && (side === 'left' || side === 'right') ? null : line);
            const fill = name === 'blue' || name === 'banded' ? i === 0 ? '4472C4' : name === 'banded' && i % 2 ? 'D9E2F3' : '' : '';
            c.dataset.fill = fill;
            c.style.backgroundColor = fill ? '#' + fill : 'transparent';
            for (const n of blocksIn(c).flatMap(p => { const r = document.createRange(); r.selectNodeContents(p); return textsIn(r); })) {
                const inner = isolate(n), white = hex(inner.style.color) === 'FFFFFF';
                if (i === 0 && fill) applyTo(inner, 'c', 'FFFFFF'); else if (white) applyTo(inner, 'c', null);
                if (i === 0 && name !== 'plain' && name !== 'grid') applyTo(inner, 'b', true);
            }
        }
    });
    rows.forEach(tr => cellsOf(tr).forEach(c => c.dataset.bd = bordersOf(c)));
    caretAt(table.querySelector('td:not(.vm)'));
    commit('table');
}

function sum() {
    const cell = needCells()[0];
    if (!cell) return;
    const rows = rowsOf(cell.closest('table')), at = startsOf(cell.parentNode).get(cell), row = rows.indexOf(cell.parentNode);
    const read = c => { const t = c?.textContent.replaceAll(ZW, '').replace(/[\s₫đ%]|VND/gi, '') ?? ''; return /^-?\d{1,3}(\.\d{3})+(,\d+)?$|^-?\d+(,\d+)?$/.test(t) ? parseFloat(t.replaceAll('.', '').replace(',', '.')) : /^-?\d+\.\d+$/.test(t) ? parseFloat(t) : null; };
    const above = rows.slice(0, row).map(tr => { const map = startsOf(tr); return read(cellsOf(tr).find(c => map.get(c) === at)); }).filter(v => v !== null);
    const before = cellsOf(cell.parentNode).filter(c => startsOf(cell.parentNode).get(c) < at).map(read).filter(v => v !== null);
    const values = above.length ? above : before;
    if (!values.length) return warn('Không có số nào ở trên hoặc bên trái ô này để cộng.');
    insertText(values.reduce((a, b) => a + b, 0).toLocaleString('vi-VN', { maximumFractionDigits: 6 }));
}

/** Bảng thành chữ: mỗi hàng một đoạn, các ô cách nhau bằng tab. */
function tableToText() {
    const table = needCells()[0]?.closest('table');
    if (!table) return;
    const lines = rowsOf(table).map(tr => {
        const p = newPara();
        cellsOf(tr).filter(c => c.dataset.vm !== 'cont').forEach((c, i) => {
            if (i) p.append('\t');
            blocksIn(c).forEach((b, n) => { if (n) p.append(' '); p.append(...(b.nodeName === 'P' && !isBlank(b) ? b.childNodes : [])); });
        });
        if (p.childNodes.length > 1) p.querySelector(':scope > br')?.remove();
        return p;
    });
    table.replaceWith(...lines);
    caretAt(lines[0]);
    commit('table');
}

function textToTable() {
    const all = parasIn(ready());
    if (cellOf(all[0])) return warn('Chữ đang nằm trong bảng.');
    if (all.some((p, i) => i && p.previousElementSibling !== all[i - 1])) return warn('Hãy chọn các đoạn chữ liền nhau.');
    const lines = all.map(p => p.textContent.replaceAll(ZW, '')), by = lines.some(l => l.includes('\t')) ? '\t' : lines.some(l => l.includes(';')) ? ';' : ',';
    const parts = lines.map(l => l.split(by)), columns = Math.min(30, Math.max(...parts.map(p => p.length)));
    const table = makeTable(Array(columns).fill(Math.floor(room() / columns * 10) / 10), parts.length);
    rowsOf(table).forEach((tr, i) => [...tr.cells].forEach((c, n) => { const text = parts[i][n]?.trim(); if (text) c.firstChild.replaceChildren(text); }));
    all[0].before(table);
    all.forEach(p => p.remove());
    if (table.nextElementSibling?.nodeName !== 'P') table.after(newPara());
    caretAt(table.querySelector('td'));
    commit('insert');
}

// Kéo mép phải của ô để đổi bề rộng cột.
let sizing = null;

function columnEdge(e) {
    const cell = e.target.closest?.('#doc td');
    if (!cell || cell.closest('.kb')) return null;
    const box = cell.getBoundingClientRect(), map = startsOf(cell.parentNode);
    if (box.right - e.clientX < 5) return { table: cell.closest('table'), at: map.get(cell) + spanOf(cell) - 1 };
    if (e.clientX - box.left < 5 && map.get(cell) > 0) return { table: cell.closest('table'), at: map.get(cell) - 1 };
    return null;
}

root.addEventListener('mousemove', e => { if (!sizing && !e.buttons) root.classList.toggle('sizing', !!columnEdge(e)); });
root.addEventListener('pointerdown', e => {
    const found = e.button === 0 && columnEdge(e);
    if (!found) return;
    e.preventDefault();
    const cols = [...found.table.querySelectorAll(':scope > colgroup > col')], a = cols[found.at], b = cols[found.at + 1];
    sizing = { a, b, table: found.table, x: e.clientX, wa: pt(a.style.width), wb: b && pt(b.style.width) };
    root.setPointerCapture(e.pointerId);
});
root.addEventListener('pointermove', e => {
    if (!sizing) return;
    const { a, b, wa, wb, x, table } = sizing, by = Math.max(12 - wa, Math.min(b ? wb - 12 : 1000, (e.clientX - x) / zoom / PX));
    a.style.width = Math.round((wa + by) * 10) / 10 + 'pt';
    if (b) b.style.width = Math.round((wb - by) * 10) / 10 + 'pt';
    fit(table);
});
root.addEventListener('pointerup', () => {
    if (!sizing) return;
    const { table, a, wa } = sizing;
    sizing = null;
    if (Math.abs(pt(a.style.width) - wa) > 0.2) { table.dataset.gw = ''; commit('table'); }
});
root.addEventListener('mousedown', e => { if (sizing) e.preventDefault(); });

// ---- Đếm từ ----

function countDialog() {
    const r = range(), whole = [...root.querySelectorAll('p')].map(p => p.textContent.replaceAll(ZW, '')), some = r && !r.collapsed ? getSelection().toString().replaceAll(ZW, '') : '';
    const facts = (name, lines) => {
        const text = lines.join('\n'), n = v => v.toLocaleString('vi-VN');
        return { type: 'info', label: `${name}: ${n(text.match(/\S+/g)?.length ?? 0)} từ, ${n([...text.replace(/\s/g, '')].length)} ký tự (${n([...text.replace(/\n/g, '')].length)} kể cả dấu cách), ${n(lines.filter(l => l.trim()).length)} đoạn` };
    };
    ask('Đếm từ', [facts('Cả tài liệu', whole), ...(some ? [facts('Phần đang chọn', some.split('\n'))] : []), { type: 'info', label: `Số trang: ${pages}` }]);
}

// ---- Trợ lý AI ----

const paras = () => [...root.querySelectorAll('p')].filter(p => !p.closest('.kb'));

function oneOf(all, n) {
    if (!(n >= 1 && n <= all.length)) throw new Error(`Số đoạn phải từ 1 đến ${all.length}. Xem lại bằng read_document.`);
    return all[n - 1];
}

const AI = {
    info() {
        const s = status();
        return `${pages} trang, ${paras().reduce((n, p) => n + (p.textContent.match(/\S+/g)?.length ?? 0), 0)} từ, ${paras().length} đoạn. Con trỏ ở trang ${s.page}. Khổ giấy ${cm(page.w)} x ${cm(page.h)} cm, lề trên ${cm(page.top)}, dưới ${cm(page.bottom)}, trái ${cm(page.left)}, phải ${cm(page.right)} cm.`
            + (setup.head ? ` Đầu trang: "${setup.head}".` : '') + (setup.foot ? ` Chân trang: "${setup.foot}".` : '') + (s.chosen ? ` Người dùng đang chọn: "${getSelection().toString().replaceAll(ZW, '').slice(0, 2000)}"` : '');
    },
    read({ from = 1, to }) {
        const all = paras(), lines = [];
        let size = 0, i = Math.max(1, from);
        for (; i <= Math.min(all.length, to ?? all.length) && size < 24000; i++) {
            const p = all[i - 1], cell = cellOf(p), level = levelOfHeading(p);
            const where = cell ? ` [bảng ${[...root.querySelectorAll('table')].indexOf(cell.closest('table')) + 1}, hàng ${rowsOf(cell.closest('table')).indexOf(cell.parentNode) + 1}, ô ${cellsOf(cell.parentNode).indexOf(cell) + 1}]` : '';
            const line = `${i}.${level ? ` [Tiêu đề ${level}]` : ''}${where} ${p.dataset.marker ?? ''}${p.textContent.replaceAll(ZW, '')}${p.querySelector('img') ? ' [ảnh]' : ''}`;
            lines.push(line);
            size += line.length;
        }
        return lines.join('\n') + (i <= Math.min(all.length, to ?? all.length) ? `\n… còn nữa, đọc tiếp từ đoạn ${i} (tài liệu có ${all.length} đoạn).` : '');
    },
    find({ text }) {
        const all = paras(), found = matches(text, false).map(r => all.indexOf(paraOf(r.startContainer)) + 1);
        return found.length ? `Có ${found.length} chỗ, ở các đoạn: ${[...new Set(found)].join(', ')}` : `Không có "${text}" trong tài liệu.`;
    },
    replace({ find, text, exact, paragraph }) {
        const all = paras();
        let found = matches(find, exact !== false);
        if (paragraph) found = found.filter(r => paraOf(r.startContainer) === oneOf(all, paragraph));
        if (!found.length) throw new Error(`Không có "${find}" ở chỗ cần thay.`);
        found.reverse().forEach(r => swap(r, text ?? ''));
        return `Đã thay ${found.length} chỗ.`;
    },
    write({ paragraph, text }) {
        const p = oneOf(paras(), paragraph), r = document.createRange();
        if (p.querySelector('img, .k')) throw new Error('Đoạn này có hình, cước chú hoặc phần chỉ xem; hãy dùng replace_text để sửa từng chỗ.');
        r.selectNodeContents(p);
        const mark = cut(r);
        p.querySelectorAll('br').forEach(b => b.remove());
        text ? mark.data = text : hold(p);
        select(mark.isConnected ? mark : p, 0);
        return 'Đã viết lại đoạn.';
    },
    insert({ after, html }) {
        const all = paras(), blocks = convertHtml(html).blocks;
        if (!blocks.length) throw new Error('Nội dung trống.');
        if (after === 0) all[0] ? topOf(all[0]).before(...blocks) : root.append(...blocks);
        else {
            const last = after === undefined || after === null ? null : oneOf(all, after);
            if (last) last.after(...blocks);
            else {
                const end = blocksIn(root).at(-1);
                end.nodeName === 'P' && isBlank(end) && !('sect' in end.dataset) ? end.before(...blocks) : end.after(...blocks);
            }
        }
        caretAt(blocks.at(-1), true);
        return `Đã chèn ${blocks.length} khối.`;
    },
    remove({ from, to }) {
        const all = paras(), gone = all.slice(all.indexOf(oneOf(all, from)), all.indexOf(oneOf(all, to ?? from)) + 1), boxes = new Set(gone.map(p => p.parentNode));
        gone.forEach(p => p.remove());
        for (const table of new Set([...boxes].map(b => b.closest?.('table')).filter(Boolean))) if (!table.textContent.replaceAll(ZW, '').trim() && [...table.querySelectorAll('td')].every(c => !c.querySelector('p'))) table.remove();
        for (const b of boxes) if (b.isConnected) tidy(b);
        caretAt(root.firstElementChild);
        return `Đã xoá ${gone.length} đoạn.`;
    },
    format(a) {
        const all = paras();
        let targets;
        if (a.find) {
            targets = matches(a.find, false);
            if (a.from) targets = targets.filter(r => { const n = all.indexOf(paraOf(r.startContainer)) + 1; return n >= a.from && n <= (a.to ?? a.from); });
        } else {
            targets = (a.from ? all.slice(all.indexOf(oneOf(all, a.from)), all.indexOf(oneOf(all, a.to ?? a.from)) + 1) : all).map(p => { const r = document.createRange(); r.selectNodeContents(p); return r; });
        }
        if (!targets.length) throw new Error('Không có chỗ nào khớp để định dạng.');
        const touched = new Set(targets.map(r => paraOf(r.startContainer) ?? r.startContainer));
        const id = a.style && Object.keys(styles).find(k => a.style === 'normal' ? k === plain : styles[k].heading === +a.style.replace('heading', ''));
        for (const p of touched) {
            if (id) setStyle(p, id);
            if (a.align) p.style.textAlign = a.align;
            if (a.line) setLine(p, 'a' + Math.round(a.line * 240));
            if (a.before !== undefined) p.style.marginTop = a.before + 'pt';
            if (a.after !== undefined) p.style.marginBottom = a.after + 'pt';
            if (a.first !== undefined) p.style.textIndent = a.first * CM + 'pt';
        }
        if (a.list) {
            const kind = a.list === 'none' ? null : newList(a.list);
            for (const p of touched) { dropList(p); if (kind) [p.dataset.num, p.dataset.lvl] = [kind, 0]; }
        }
        if (a.color && !/^#?[0-9a-f]{6}$/i.test(a.color) || a.highlight && !/^(none|#?[0-9a-f]{6})$/i.test(a.highlight)) throw new Error('Màu phải ghi dạng #RRGGBB.');
        const keys = { b: a.bold, i: a.italic, u: a.underline, f: a.font, z: a.size, c: a.color?.replace('#', '').toUpperCase(), h: a.highlight === undefined ? undefined : a.highlight === 'none' ? null : a.highlight.replace('#', '').toUpperCase() };
        const nodes = Object.values(keys).some(v => v !== undefined) ? targets.map(textsIn) : [];
        for (const n of nodes.flat()) for (const [k, v] of Object.entries(keys)) if (v !== undefined) applyTo(isolate(n), k, v);
        touched.forEach(join);
        return `Đã định dạng ${targets.length} chỗ.`;
    },
    page(a) {
        const next = { page: {} };
        if (a.paper) { if (!PAPERS[a.paper]) throw new Error('Khổ giấy phải là ' + Object.keys(PAPERS).join(', ')); [next.page.w, next.page.h] = PAPERS[a.paper]; }
        const [w, h] = [next.page.w ?? page.w, next.page.h ?? page.h], wide = a.landscape ?? page.w > page.h;
        [next.page.w, next.page.h] = wide ? [Math.max(w, h), Math.min(w, h)] : [Math.min(w, h), Math.max(w, h)];
        for (const side of ['top', 'right', 'bottom', 'left']) if (a[side] !== undefined) next.page[side] = Math.max(0, Math.min(10, a[side])) * CM;
        for (const [from, to] of [['header', 'head'], ['footer', 'foot'], ['watermark', 'mark']]) if (a[from] !== undefined) next[to] = String(a[from]);
        if (a.columns) next.cols = Math.max(1, Math.min(3, a.columns));
        change(next);
        return 'Đã đổi thiết lập trang.';
    },
    toc() { if (!headings().length) throw new Error('Chưa có đoạn nào kiểu heading1, heading2, heading3.'); toc(); return 'Đã chèn hoặc cập nhật mục lục.'; },
    undo() { travel(-1); return 'Đã hoàn tác một bước.'; },
};

const topOf = el => { while (el.parentNode !== root) el = el.parentNode; return el; };

/** Trợ lý AI gọi vào đây; câu trả lời bắt đầu bằng "!" là không làm được. */
function assistant(name, args) {
    try {
        if (!dialog.hidden) return '!Người dùng đang mở một hộp thoại. Nhờ họ đóng lại rồi làm tiếp.';
        if (composing) return '!Người dùng đang gõ dở. Thử lại sau.';
        const before = history[at]?.version, clean = Object.fromEntries(Object.entries(args).filter(([, v]) => v !== null && v !== ''  || name === 'write' || name === 'replace' || name === 'page'));
        const said = AI[name](clean);
        if (!['info', 'read', 'find', 'undo'].includes(name)) { commit('ai'); if (history[at].version !== before) reveal(); }
        return said;
    } catch (error) {
        if (!['info', 'read', 'find'].includes(name)) commit('ai');
        return '!' + error.message;
    }
}

// ---- Hình vẽ ra ảnh: hình dạng, SmartArt, biểu đồ, WordArt ----

// Cách vẽ được nhớ trong data-make và ghi kèm ảnh, nên bấm đúp vào hình là sửa lại được, kể cả khi mở lại file.
const svgText = text => String(text).replace(/[&<>"]/g, c => `&#${c.charCodeAt(0)};`);

function wrapWords(text, width, size) {
    const most = Math.max(3, Math.floor(width / (size * 0.54))), lines = [];
    for (const part of String(text).split('\n')) {
        let line = '';
        for (const word of part.split(' ')) {
            if (line && (line + ' ' + word).length > most) { lines.push(line); line = word; } else line = line ? line + ' ' + word : word;
        }
        lines.push(line);
    }
    return lines;
}

function label(text, x, y, width, size, color, more = '') {
    const lines = wrapWords(text, width, size);
    return `<text x="${x}" font-size="${size}" fill="${color}" text-anchor="middle" ${more}>` + lines.map((l, i) => `<tspan x="${x}" y="${y + (i - (lines.length - 1) / 2) * size * 1.25 + size * 0.35}">${svgText(l)}</tspan>`).join('') + '</text>';
}

const TINTS = ['#4472C4', '#ED7D31', '#A5A5A5', '#FFC000', '#5B9BD5', '#70AD47', '#264478', '#9E480E'];
const darkText = color => { const n = parseInt(color.slice(1), 16); return (n >> 16) * 0.3 + (n >> 8 & 255) * 0.59 + (n & 255) * 0.11 > 150 ? '#000000' : '#FFFFFF'; };
const SHAPES = [['rect', 'Chữ nhật'], ['round', 'Chữ nhật bo góc'], ['ellipse', 'Hình tròn, bầu dục'], ['triangle', 'Tam giác'], ['diamond', 'Hình thoi'], ['hexagon', 'Lục giác'], ['star', 'Ngôi sao'], ['arrow', 'Mũi tên khối'], ['callout', 'Khung lời thoại'], ['line', 'Đường thẳng'], ['pointer', 'Đường có mũi tên']];
const SMARTS = [['list', 'Danh sách khối'], ['process', 'Quy trình (các bước nối tiếp)'], ['cycle', 'Vòng tròn lặp lại'], ['pyramid', 'Kim tự tháp'], ['tree', 'Sơ đồ tổ chức']];
const CHARTS = [['column', 'Cột đứng'], ['bar', 'Thanh ngang'], ['line', 'Đường'], ['pie', 'Tròn']];
const ARTS = [['fill', 'Chữ đặc'], ['outline', 'Chữ viền'], ['shadow', 'Chữ đổ bóng'], ['blend', 'Chữ chuyển màu']];

const DRAW = {
    shape({ shape, text, w, h, fill, line, empty }) {
        [w, h] = [w * CM, h * CM];
        const paint = `fill="${empty ? 'none' : fill}" stroke="${line}" stroke-width="1.5" stroke-linejoin="round"`, m = 2, r = w - m, b = h - m, x = w / 2, y = h / 2;
        const poly = points => `<polygon points="${points.map(p => p.join()).join(' ')}" ${paint}/>`;
        const star = () => Array.from({ length: 10 }, (_, i) => { const a = Math.PI * (i / 5 - 0.5), k = i % 2 ? 0.4 : 1; return [x + Math.cos(a) * (x - m) * k, y + Math.sin(a) * (y - m) * k]; });
        const body = {
            rect: () => `<rect x="${m}" y="${m}" width="${w - 2 * m}" height="${h - 2 * m}" ${paint}/>`,
            round: () => `<rect x="${m}" y="${m}" width="${w - 2 * m}" height="${h - 2 * m}" rx="${Math.min(w, h) * 0.16}" ${paint}/>`,
            ellipse: () => `<ellipse cx="${x}" cy="${y}" rx="${x - m}" ry="${y - m}" ${paint}/>`,
            triangle: () => poly([[x, m], [r, b], [m, b]]),
            diamond: () => poly([[x, m], [r, y], [x, b], [m, y]]),
            hexagon: () => poly([[w * 0.22, m], [w * 0.78, m], [r, y], [w * 0.78, b], [w * 0.22, b], [m, y]]),
            star: () => poly(star()),
            arrow: () => poly([[m, h * 0.28], [w * 0.62, h * 0.28], [w * 0.62, m], [r, y], [w * 0.62, b], [w * 0.62, h * 0.72], [m, h * 0.72]]),
            callout: () => poly([[m, m], [r, m], [r, h * 0.74], [w * 0.42, h * 0.74], [w * 0.2, b], [w * 0.22, h * 0.74], [m, h * 0.74]]),
            line: () => `<line x1="${m}" y1="${y}" x2="${r}" y2="${y}" stroke="${line}" stroke-width="1.5"/>`,
            pointer: () => `<line x1="${m}" y1="${y}" x2="${r - 8}" y2="${y}" stroke="${line}" stroke-width="1.5"/><polygon points="${r - 10},${y - 5} ${r},${y} ${r - 10},${y + 5}" fill="${line}"/>`,
        }[shape]();
        const isLine = shape === 'line' || shape === 'pointer';
        return { w, h, alt: text || SHAPES.find(s => s[0] === shape)[1], svg: body + (text ? label(text, x, isLine ? y - 10 : shape === 'callout' ? h * 0.37 : shape === 'triangle' ? h * 0.66 : y, w * (/diamond|triangle|star/.test(shape) ? 0.55 : 0.86), 11, empty || isLine ? '#000000' : darkText(fill)) : '') };
    },
    art({ text, style, size, color }) {
        const pen = document.createElement('canvas').getContext('2d'), lines = text.split('\n');
        pen.font = `bold ${size}px "Segoe UI"`;
        const w = Math.max(...lines.map(l => pen.measureText(l).width)) + size * 0.5, h = lines.length * size * 1.3 + size * 0.2;
        const draw = (dx, dy, look) => lines.map((l, i) => `<text x="${w / 2 + dx}" y="${size * (1.05 + i * 1.3) + dy}" font-size="${size}" font-weight="bold" text-anchor="middle" ${look}>${svgText(l)}</text>`).join('');
        const looks = {
            fill: () => draw(0, 0, `fill="${color}"`),
            outline: () => draw(0, 0, `fill="#FFFFFF" stroke="${color}" stroke-width="${size / 22}"`),
            shadow: () => draw(size / 14, size / 14, 'fill="#000000" fill-opacity="0.28"') + draw(0, 0, `fill="${color}"`),
            blend: () => `<defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="${color}"/><stop offset="1" stop-color="#ED7D31"/></linearGradient></defs>` + draw(0, 0, 'fill="url(#g)"'),
        };
        return { w, h, alt: text, svg: looks[style]() };
    },
    smart({ layout, text, color }) {
        const all = text.split('\n').filter(l => l.trim()), items = all.map(l => l.replace(/^[\s\-–+•]+/, '')), n = items.length, w = 430, ink = darkText(color);
        const box = (x, y, bw, bh, t, size = 11) => `<rect x="${x}" y="${y}" width="${bw}" height="${bh}" rx="6" fill="${color}"/>` + label(t, x + bw / 2, y + bh / 2, bw - 10, size, ink);
        const alt = 'Sơ đồ: ' + items.join(', ');
        if (layout === 'list') return { w, h: n * 42 - 6, alt, svg: items.map((t, i) => box(0, i * 42, w, 36, t, 12)).join('') };
        if (layout === 'process') {
            const per = Math.min(4, n), bw = (w - (per - 1) * 24) / per, rows = Math.ceil(n / per);
            return { w, h: rows * 78 - 14, alt, svg: items.map((t, i) => {
                const x = i % per * (bw + 24), y = Math.floor(i / per) * 78;
                return box(x, y, bw, 64, t) + (i % per < per - 1 && i < n - 1 ? `<polygon points="${x + bw + 5},${y + 24} ${x + bw + 19},${y + 32} ${x + bw + 5},${y + 40}" fill="#7F7F7F"/>` : '');
            }).join('') };
        }
        if (layout === 'pyramid') {
            const h = Math.max(160, n * 44), at = y => y / h * w / 2;
            return { w, h, alt, svg: items.map((t, i) => {
                const [a, b] = [h * i / n + 1, h * (i + 1) / n - 1], c = TINTS[i % TINTS.length];
                return `<polygon points="${w / 2 - at(a)},${a} ${w / 2 + at(a)},${a} ${w / 2 + at(b)},${b} ${w / 2 - at(b)},${b}" fill="${c}"/>` + label(t, w / 2, (a + b) / 2 + (i ? 0 : 6), Math.max(50, at((a + b) / 2) * 2 - 10), i ? 11 : 9, darkText(c));
            }).join('') };
        }
        if (layout === 'cycle') {
            const h = 300, spot = i => { const a = Math.PI * 2 * i / n - Math.PI / 2; return [w / 2 + Math.cos(a) * 150, h / 2 + Math.sin(a) * 118]; };
            return { w, h, alt, svg: `<ellipse cx="${w / 2}" cy="${h / 2}" rx="150" ry="118" fill="none" stroke="#BFBFBF" stroke-width="5"/>`
                + items.map((_, i) => { const a = Math.PI * 2 * (i + 0.5) / n - Math.PI / 2, x = w / 2 + Math.cos(a) * 150, y = h / 2 + Math.sin(a) * 118; return `<polygon points="-7,-8 9,0 -7,8" fill="#7F7F7F" transform="translate(${x} ${y}) rotate(${Math.atan2(Math.cos(a) * 118, -Math.sin(a) * 150) * 180 / Math.PI})"/>`; }).join('')
                + items.map((t, i) => { const [x, y] = spot(i); return box(x - 55, y - 22, 110, 44, t, 10); }).join('') };
        }
        // Sơ đồ tổ chức: số dấu gạch (hoặc tab) ở đầu dòng là cấp.
        const nodes = all.map((l, i) => ({ t: items[i], level: /^[\s\-–+•]*/.exec(l)[0].replace(/\s{2,}|\t/g, '-').replace(/[^\-–+•]/g, '').length, kids: [] })), top = [], line = [];
        for (const node of nodes) {
            while (line.length && line.at(-1).level >= node.level) line.pop();
            (line.at(-1)?.kids ?? top).push(node);
            line.push(node);
        }
        let leaf = 0, deep = 0;
        const place = (node, depth) => { deep = Math.max(deep, depth); node.y = depth; node.kids.forEach(k => place(k, depth + 1)); node.x = node.kids.length ? (node.kids[0].x + node.kids.at(-1).x) / 2 : leaf++; };
        top.forEach(t => place(t, 0));
        const step = Math.max(76, w / leaf), bw = Math.min(120, step - 10), cx = node => (node.x + 0.5) * step;
        return { w: step * leaf, h: (deep + 1) * 66 - 28, alt, svg: nodes.flatMap(p => p.kids.map(k => `<path d="M${cx(p)},${p.y * 66 + 38}V${p.y * 66 + 52}H${cx(k)}V${k.y * 66}" fill="none" stroke="#7F7F7F" stroke-width="1.2"/>`)).join('') + nodes.map(p => box(cx(p) - bw / 2, p.y * 66, bw, 38, p.t, 9.5)).join('') };
    },
    chart({ type, title, data }) {
        const { names, series } = readChart(data), w = 430, h = 260, top = title ? 34 : 12, parts = [], n = names.length;
        if (title) parts.push(label(title, w / 2, 16, w, 14, '#404040', 'font-weight="bold"'));
        const say = v => v.toLocaleString('vi-VN', { maximumFractionDigits: 2 });
        const legend = list => { let x = Math.max(8, w / 2 - list.join('').length * 3 - list.length * 12); list.forEach((t, i) => { parts.push(`<rect x="${x}" y="${h - 14}" width="8" height="8" fill="${TINTS[i % TINTS.length]}"/><text x="${x + 11}" y="${h - 6.5}" font-size="9" fill="#404040">${svgText(t)}</text>`); x += 24 + t.length * 5.2; }); };
        if (type === 'pie') {
            const values = series[0].values.map(v => Math.max(0, v)), sum = values.reduce((a, b) => a + b, 0) || 1, r = (h - top - 34) / 2, x = w / 2, y = top + r + 4;
            let a = -Math.PI / 2;
            values.forEach((v, i) => {
                const b = a + v / sum * Math.PI * 2, mid = (a + b) / 2, fill = TINTS[i % TINTS.length];
                if (v >= sum) parts.push(`<circle cx="${x}" cy="${y}" r="${r}" fill="${fill}"/>`);
                else if (v) parts.push(`<path d="M${x},${y}L${x + r * Math.cos(a)},${y + r * Math.sin(a)}A${r},${r} 0 ${b - a > Math.PI ? 1 : 0} 1 ${x + r * Math.cos(b)},${y + r * Math.sin(b)}Z" fill="${fill}" stroke="#fff"/>`);
                if (v / sum > 0.04) parts.push(label(say(Math.round(v / sum * 1000) / 10) + '%', x + r * 0.65 * Math.cos(mid), y + r * 0.65 * Math.sin(mid), 60, 9.5, darkText(fill)));
                a = b;
            });
            legend(names);
        } else {
            const every = series.flatMap(s => s.values), low = Math.min(0, ...every), high = Math.max(0, ...every), raw = (high - low || 1) / 5, unit = 10 ** Math.floor(Math.log10(raw)), step = [1, 2, 2.5, 5, 10].map(k => k * unit).find(k => k >= raw);
            const from = Math.floor(low / step) * step, to = Math.max(from + step, Math.ceil(high / step) * step), flat = type === 'bar', left = flat ? 90 : 48, right = w - 14, bottom = h - (series.length > 1 ? 40 : 24);
            const [x, y] = [v => left + (v - from) / (to - from) * (right - left), v => bottom - (v - from) / (to - from) * (bottom - top)], gap = (flat ? bottom - top : right - left) / n, thick = gap * 0.7 / series.length;
            for (let v = from; v <= to + step / 2; v += step) {
                parts.push(flat ? `<line x1="${x(v)}" y1="${top}" x2="${x(v)}" y2="${bottom}" stroke="#D9D9D9"/><text x="${x(v)}" y="${bottom + 12}" font-size="8.5" text-anchor="middle" fill="#595959">${say(+v.toPrecision(12))}</text>`
                    : `<line x1="${left}" y1="${y(v)}" x2="${right}" y2="${y(v)}" stroke="#D9D9D9"/><text x="${left - 5}" y="${y(v) + 3}" font-size="8.5" text-anchor="end" fill="#595959">${say(+v.toPrecision(12))}</text>`);
            }
            names.forEach((t, i) => parts.push(flat ? `<text x="${left - 5}" y="${top + gap * (i + 0.5) + 3}" font-size="8.5" text-anchor="end" fill="#404040">${svgText(t.length > 16 ? t.slice(0, 15) + '…' : t)}</text>` : label(t, left + gap * (i + 0.5), bottom + 10, gap, 8.5, '#404040')));
            series.forEach((s, k) => {
                const fill = TINTS[k % TINTS.length];
                if (type === 'line') parts.push(`<polyline points="${s.values.map((v, i) => `${left + gap * (i + 0.5)},${y(v)}`).join(' ')}" fill="none" stroke="${fill}" stroke-width="2.2"/>` + s.values.map((v, i) => `<circle cx="${left + gap * (i + 0.5)}" cy="${y(v)}" r="3" fill="${fill}"/>`).join(''));
                else s.values.forEach((v, i) => { const a = gap * (i + 0.15) + thick * k; parts.push(flat ? `<rect x="${Math.min(x(0), x(v))}" y="${top + a}" width="${Math.abs(x(v) - x(0))}" height="${thick}" fill="${fill}"/>` : `<rect x="${left + a}" y="${Math.min(y(0), y(v))}" width="${thick}" height="${Math.abs(y(v) - y(0))}" fill="${fill}"/>`); });
            });
            if (series.length > 1) legend(series.map(s => s.name));
        }
        return { w, h, alt: 'Biểu đồ' + (title ? ': ' + title : ''), svg: parts.join('') };
    },
};

/** Mỗi dòng "Tên; số; số…"; dòng đầu không có số là tên các cột số. */
function readChart(data) {
    const rows = data.split('\n').filter(l => l.trim()).map(l => l.split(/[;\t]/).map(c => c.trim())), number = t => t ? Number(t.replace(/\s/g, '').replace(',', '.')) : NaN;
    const head = rows.length && rows[0].slice(1).every(c => Number.isNaN(number(c))) ? rows.shift() : null, count = Math.max(0, ...rows.map(r => r.length - 1));
    if (!rows.length || !count) throw new Error('Mỗi dòng ghi: Tên; số. Ví dụ: Quý 1; 120');
    const bad = rows.find(r => r.slice(1).some(c => Number.isNaN(number(c))));
    if (bad) throw new Error(`Dòng “${bad.join('; ')}” có chỗ không phải số.`);
    return { names: rows.map(r => r[0]), series: Array.from({ length: count }, (_, i) => ({ name: head?.[i + 1] || `Dãy ${i + 1}`, values: rows.map(r => number(r[i + 1] ?? '0')) })) };
}

async function drawPicture(make, old) {
    try {
        const { w, h, svg, alt } = DRAW[make.kind](make), picture = new Image(), canvas = document.createElement('canvas');
        picture.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="${w * 3}" height="${h * 3}" viewBox="0 0 ${w} ${h}" font-family="Segoe UI, Arial, sans-serif">${svg}</svg>`);
        await picture.decode();
        [canvas.width, canvas.height] = [Math.ceil(w * 3), Math.ceil(h * 3)];
        canvas.getContext('2d').drawImage(picture, 0, 0);
        const img = await addPicture(await new Promise(ok => canvas.toBlob(ok, 'image/png'))), scale = Math.min(1, room() / w);
        [img.style.width, img.style.height, img.alt, img.dataset.make] = [Math.round(w * scale * 10) / 10 + 'pt', Math.round(h * scale * 10) / 10 + 'pt', alt, JSON.stringify(make)];
        if (old?.isConnected) { unpick(); old.replaceWith(img); } else insertInline(img);
        commit('insert');
        reveal();
    } catch (error) {
        warn('Không vẽ được: ' + error.message);
    }
}

const ASK = {
    shape: v => ['Hình dạng', [
        { id: 'shape', label: 'Hình', type: 'select', value: v.shape ?? 'rect', options: SHAPES }, { id: 'text', label: 'Chữ trong hình', type: 'area', rows: 2, value: v.text },
        { id: 'w', label: 'Bề ngang', type: 'number', value: v.w ?? 5, unit: 'cm', min: 0.5, max: 40 }, { id: 'h', label: 'Chiều cao', type: 'number', value: v.h ?? (/line|pointer/.test(v.shape) ? 1 : 3), unit: 'cm', min: 0.5, max: 40 },
        { id: 'fill', label: 'Màu nền', type: 'color', value: v.fill ?? '#4472C4' }, { id: 'empty', label: 'Không tô nền', type: 'check', value: v.empty }, { id: 'line', label: 'Màu viền', type: 'color', value: v.line ?? '#2F528F' }]],
    art: v => ['WordArt', [
        { id: 'text', label: 'Chữ', type: 'area', rows: 2, value: v.text || 'Chữ của bạn' }, { id: 'style', label: 'Kiểu', type: 'select', value: v.style ?? 'fill', options: ARTS },
        { id: 'size', label: 'Cỡ chữ', type: 'number', value: v.size ?? 36, min: 8, max: 200 }, { id: 'color', label: 'Màu', type: 'color', value: v.color ?? '#4472C4' }]],
    smart: v => ['SmartArt', [
        { id: 'layout', label: 'Kiểu sơ đồ', type: 'select', value: v.layout ?? 'process', options: SMARTS }, { id: 'text', label: 'Mỗi dòng một ô', type: 'area', rows: 6, value: v.text || 'Bước 1\nBước 2\nBước 3' },
        { type: 'info', label: 'Sơ đồ tổ chức: gõ dấu - ở đầu dòng để lùi xuống một cấp, -- là hai cấp.' }, { id: 'color', label: 'Màu', type: 'color', value: v.color ?? '#4472C4' }]],
    chart: v => ['Biểu đồ', [
        { id: 'type', label: 'Loại', type: 'select', value: v.type ?? 'column', options: CHARTS }, { id: 'title', label: 'Tên biểu đồ', type: 'text', value: v.title },
        { id: 'data', label: 'Số liệu', type: 'area', rows: 7, value: v.data || 'Quý; Năm nay; Năm trước\nQuý 1; 120; 90\nQuý 2; 150; 110\nQuý 3; 90; 100\nQuý 4; 180; 140' },
        { type: 'info', label: 'Mỗi dòng: tên, rồi các số, cách nhau bằng dấu chấm phẩy. Chép từ Excel dán vào cũng được. Biểu đồ tròn chỉ dùng cột số đầu tiên.' }]],
};

function drawDialog(kind, value = {}, old) {
    const [title, fields] = ASK[kind](value);
    ask((old ? 'Sửa ' : 'Chèn ') + title, fields, v => {
        const make = { kind, ...v };
        if ((kind === 'art' || kind === 'smart') && !v.text.trim()) return 'Hãy gõ chữ.';
        if (kind === 'chart') try { readChart(v.data); } catch (error) { return error.message; }
        drawPicture(make, old);
    }, old ? 'Sửa' : 'Chèn');
}

function madeOf(img) {
    try { const make = JSON.parse(img.dataset.make); return ASK[make.kind] ? make : null; } catch { return null; }
}

root.addEventListener('dblclick', e => {
    if (e.target.closest?.('.kb')) return;
    const make = e.target.nodeName === 'IMG' && madeOf(e.target), math = e.target.closest?.('.eq');
    if (make) drawDialog(make.kind, make, e.target);
    else if (math?.dataset.q !== undefined) mathDialog(math);
});

// ---- Phương trình ----

const GREEK = { alpha: 'α', beta: 'β', gamma: 'γ', delta: 'δ', epsilon: 'ε', theta: 'θ', lambda: 'λ', mu: 'μ', pi: 'π', rho: 'ρ', sigma: 'σ', tau: 'τ', phi: 'φ', omega: 'ω', Delta: 'Δ', Sigma: 'Σ', Omega: 'Ω', Phi: 'Φ', inf: '∞', oo: '∞' };
const BIG = { sum: '∑', prod: '∏', int: '∫' };
const SIGNS = { '<=': '≤', '>=': '≥', '!=': '≠', '->': '→', '+-': '±', '*': '·', '-': '−', '~': '≈' };
const FORMULAS = [['', 'Tự gõ'], ['x = (-b +- sqrt(b^2 - 4a c))/(2a)', 'Nghiệm phương trình bậc hai'], ['a^2 + b^2 = c^2', 'Định lý Pythagoras'], ['S = pi r^2', 'Diện tích hình tròn'], ['(x + y)^2 = x^2 + 2x y + y^2', 'Bình phương của tổng'], ['sum_(i=1)^n i = (n(n+1))/2', 'Tổng dãy số'], ['int_a^b f(x) d x = F(b) - F(a)', 'Tích phân'], ['sin^2 alpha + cos^2 alpha = 1', 'Lượng giác'], ['root(3; x)', 'Căn bậc ba']];

/** Đọc công thức gõ một dòng thành cây. */
function parseMath(text) {
    const tokens = text.match(/\d+(?:[.,]\d+)?|[a-zA-Z]+|<=|>=|!=|->|\+-|\S/gu) ?? [];
    let i = 0;
    const strip = node => node?.t === 'd' ? node.e : [node];
    const row = end => {
        const out = [];
        while (i < tokens.length && !end.includes(tokens[i])) {
            if (tokens[i] === '/' && out.length) { i++; const below = power(); if (!below) throw new Error('Thiếu mẫu số sau dấu /.'); out.push({ t: 'f', a: strip(out.pop()), b: strip(below) }); continue; }
            out.push(power());
        }
        return out;
    };
    const inside = end => { const e = row([end]); if (tokens[i] !== end) throw new Error(`Thiếu dấu “${end}”.`); i++; return e; };
    const power = () => {
        let node = one();
        if (!node) return node;
        let sub, sup;
        while (tokens[i] === '_' || tokens[i] === '^') { const at = tokens[i++], x = one(); if (!x) throw new Error(`Thiếu phần sau dấu ${at}.`); at === '_' ? sub = strip(x) : sup = strip(x); }
        if (node.t === 'n') return { ...node, sub, sup, e: i < tokens.length && !')};'.includes(tokens[i]) ? [power()] : [] };
        return sub || sup ? { t: 's', e: [node], sub, sup } : node;
    };
    const one = () => {
        const token = tokens[i++];
        if (token === undefined) return null;
        if (token === '(') return { t: 'd', e: inside(')') };
        if (token === '{') return { t: 'd', e: inside('}') };
        if ((token === 'sqrt' || token === 'root') && tokens[i] === '(') {
            i++;
            const first = row([')', ';']);
            if (token === 'root' && tokens[i] === ';') { i++; return { t: 'q', n: first, e: inside(')') }; }
            if (tokens[i++] !== ')') throw new Error('Thiếu dấu “)”.');
            return { t: 'q', e: first };
        }
        if (BIG[token]) return { t: 'n', x: BIG[token] };
        if (/^(sin|cos|tan|cot|log|ln|lim|max|min)$/.test(token)) return { t: 'r', x: token, name: true };
        if (/^[a-zA-Z]{2,}$/.test(token) && !GREEK[token]) { tokens.splice(i, 0, ...token.slice(1)); return { t: 'r', x: token[0] }; }
        return { t: 'r', x: GREEK[token] ?? SIGNS[token] ?? token };
    };
    const all = row([]);
    if (!all.length) throw new Error('Hãy gõ công thức.');
    return all;
}

function mathMl(nodes) {
    const box = list => `<mrow>${(list ?? []).map(show).join('')}</mrow>`;
    const show = n => {
        if (n.t === 'r') return /^[\d.,]+$/.test(n.x) ? `<mn>${n.x}</mn>` : /^[\p{L}∞]+$/u.test(n.x) ? `<mi>${n.x}</mi>` : `<mo>${svgText(n.x)}</mo>`;
        if (n.t === 'f') return `<mfrac>${box(n.a)}${box(n.b)}</mfrac>`;
        if (n.t === 'd') return `<mrow><mo>(</mo>${n.e.map(show).join('')}<mo>)</mo></mrow>`;
        if (n.t === 'q') return n.n ? `<mroot>${box(n.e)}${box(n.n)}</mroot>` : `<msqrt>${box(n.e)}</msqrt>`;
        const base = n.t === 'n' ? `<mo>${n.x}</mo>` : box(n.e), out = n.sub && n.sup ? `<msubsup>${base}${box(n.sub)}${box(n.sup)}</msubsup>` : n.sub ? `<msub>${base}${box(n.sub)}</msub>` : n.sup ? `<msup>${base}${box(n.sup)}</msup>` : base;
        return n.t === 'n' ? `<mrow>${(n.x === '∫' ? out : out.replaceAll('msubsup', 'munderover').replace(/^<msub>(.*)<\/msub>$/, '<munder>$1</munder>'))}${n.e.map(show).join('')}</mrow>` : out;
    };
    return `<math>${nodes.map(show).join('')}</math>`;
}

/** Công thức dạng Word hiểu và sửa được. */
function mathWord(nodes) {
    const all = list => (list ?? []).map(show).join('');
    const show = n => {
        if (n.t === 'r') return `<m:r>${n.name ? '<m:rPr><m:sty m:val="p"/></m:rPr>' : ''}<w:rPr><w:rFonts w:ascii="Cambria Math" w:hAnsi="Cambria Math"/></w:rPr><m:t>${svgText(n.x)}</m:t></m:r>`;
        if (n.t === 'f') return `<m:f><m:num>${all(n.a)}</m:num><m:den>${all(n.b)}</m:den></m:f>`;
        if (n.t === 'd') return `<m:d><m:e>${all(n.e)}</m:e></m:d>`;
        if (n.t === 'q') return `<m:rad>${n.n ? '' : '<m:radPr><m:degHide m:val="1"/></m:radPr>'}<m:deg>${all(n.n)}</m:deg><m:e>${all(n.e)}</m:e></m:rad>`;
        if (n.t === 'n') return `<m:nary><m:naryPr><m:chr m:val="${n.x}"/><m:limLoc m:val="${n.x === '∫' ? 'subSup' : 'undOvr'}"/><m:subHide m:val="${n.sub ? 0 : 1}"/><m:supHide m:val="${n.sup ? 0 : 1}"/></m:naryPr><m:sub>${all(n.sub)}</m:sub><m:sup>${all(n.sup)}</m:sup><m:e>${all(n.e)}</m:e></m:nary>`;
        const e = `<m:e>${all(n.e)}</m:e>`, sub = `<m:sub>${all(n.sub)}</m:sub>`, sup = `<m:sup>${all(n.sup)}</m:sup>`;
        return n.sub && n.sup ? `<m:sSubSup>${e}${sub}${sup}</m:sSubSup>` : n.sub ? `<m:sSub>${e}${sub}</m:sSub>` : `<m:sSup>${e}${sup}</m:sSup>`;
    };
    return `<m:oMath xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math" xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">${nodes.map(show).join('')}</m:oMath>`;
}

function mathDialog(old) {
    ask(old ? 'Sửa phương trình' : 'Chèn phương trình', [
        { id: 'ready', label: 'Công thức mẫu', type: 'select', value: '', options: FORMULAS }, { id: 'text', label: 'Công thức', type: 'text', value: old?.dataset.q ?? '', hint: 'x^2 + 1/2' },
        { type: 'info', label: 'Mũ: x^2. Chỉ số: x_1. Phân số: (a+b)/c. Căn: sqrt(x), root(3; x). Tổng, tích phân: sum_(i=1)^n, int_a^b. Chữ Hy Lạp gõ tên: alpha, pi.' },
    ], v => {
        try { parseMath(v.text); } catch (error) { return error.message; }
        const box = old ?? document.createElement('span');
        [box.className, box.contentEditable, box.dataset.q, box.innerHTML] = ['k eq', 'false', v.text, mathMl(parseMath(v.text))];
        box.title = '';
        if (box.dataset.k) { box.dataset.was = box.dataset.k; delete box.dataset.k; }
        if (!old) {
            insertInline(box);
            const end = document.createTextNode(ZW);
            box.after(end);
            select(end, 1);
        }
        commit('insert');
    }, old ? 'Sửa' : 'Chèn');
    const [sample, text] = dialog.querySelectorAll('select, input'), view = document.createElement('div');
    view.className = 'math';
    dialog.querySelector('.error').before(view);
    const show = () => { try { view.innerHTML = mathMl(parseMath(text.value)); } catch { view.textContent = ''; } };
    sample.onchange = () => { if (sample.value) text.value = sample.value; show(); };
    text.oninput = show;
    show();
    text.focus();
}

// ---- Thẻ đánh dấu, tham chiếu chéo ----

const markOf = name => [...root.querySelectorAll('.z[data-bm]')].find(m => m.dataset.bm === name);
const markNames = () => [...new Set([...root.querySelectorAll('.z[data-bm]')].map(m => m.dataset.bm))].filter(n => !n.startsWith('_'));

function newMark(name) {
    const mark = document.createElement('span');
    [mark.className, mark.dataset.bm] = ['z bm', name];
    return mark;
}

function goTo(name) {
    const mark = markOf(name), p = mark?.closest('p');
    if (!p) return warn('Không tìm thấy chỗ này trong tài liệu.');
    caretAt(p);
    p.scrollIntoView({ block: 'center' });
}

const followLink = url => url.startsWith('#') ? goTo(url.slice(1)) : post({ type: 'link', url });

function bookmarkDialog() {
    const names = markNames();
    ask('Thẻ đánh dấu', [{ id: 'name', label: 'Tên thẻ mới ở chỗ con trỏ', type: 'text' }, ...(names.length ? [{ id: 'old', label: 'Hoặc thẻ đã có', type: 'select', value: '', options: [['', '(không chọn)'], ...names.map(n => [n, n])] }, { id: 'drop', label: 'Xoá thẻ đã chọn (không chọn là đi tới thẻ)', type: 'check' }] : [])], v => {
        if (v.old) { if (!v.drop) return goTo(v.old);
            const mark = markOf(v.old);
            delete mark.dataset.bm;
            mark.classList.remove('bm');
            if (mark.dataset.k) { mark.dataset.gone = mark.dataset.k; delete mark.dataset.k; } else mark.remove();
            return commit('mark');
        }
        const name = v.name.trim().replace(/\s+/g, '_');
        if (!/^\p{L}[\p{L}\p{M}\p{N}_]{0,39}$/u.test(name)) return 'Tên bắt đầu bằng chữ cái, chỉ gồm chữ, số, gạch dưới, tối đa 40 ký tự.';
        if (names.includes(name)) return 'Tên này đã có.';
        const r = ready().cloneRange();
        r.collapse(true);
        r.insertNode(newMark(name));
        commit('mark');
    });
}

const CAPTION = /^(Hình|Bảng|Sơ đồ|Biểu đồ) (\d+)/;

function crossDialog() {
    const targets = [...headings().map(p => [p, 'Tiêu đề: ' + titleOf(p)]), ...paras().filter(p => CAPTION.test(p.textContent.replaceAll(ZW, ''))).map(p => [p, p.textContent.replaceAll(ZW, '')]), ...markNames().map(n => [markOf(n).closest('p'), 'Thẻ: ' + n, n])];
    if (!targets.length) return warn('Chưa có tiêu đề, tên hình, tên bảng hay thẻ đánh dấu nào để dẫn tới.');
    ask('Tham chiếu chéo', [{ id: 'to', label: 'Dẫn tới', type: 'select', value: '0', options: targets.map((t, i) => [String(i), t[1].slice(0, 70)]) }, { id: 'show', label: 'Hiện ra', type: 'select', value: 'text', options: [['text', 'Chữ ở chỗ đó'], ['page', 'Số trang']] }], v => {
        const [p, name, known] = targets[+v.to], text = p.textContent.replaceAll(ZW, '').trim();
        let id = known ?? [...p.querySelectorAll('.z[data-bm]')].map(m => m.dataset.bm).find(n => n.startsWith('_Ref'));
        const shown = v.show === 'page' ? String(pageOf(p)) : CAPTION.exec(text)?.[0] ?? (known ? text.slice(0, 80) || name : titleOf(p));
        select(ready().endContainer, range().endOffset);
        if (!id) p.prepend(newMark(id = '_Ref' + (Date.now() % 1e9)));
        setLink('#' + id, shown);
    }, 'Chèn');
}

/** Tên hình, tên bảng tự đánh số. */
function captionDialog() {
    ask('Chèn tên hình, tên bảng', [{ id: 'kind', label: 'Loại', type: 'select', value: 'Hình', options: ['Hình', 'Bảng', 'Sơ đồ', 'Biểu đồ'].map(n => [n, n]) }, { id: 'text', label: 'Nội dung', type: 'text' }], v => {
        const at = paraOf(ready().startContainer), last = paras().map(p => CAPTION.exec(p.textContent.replaceAll(ZW, ''))).filter(m => m?.[1] === v.kind).reduce((n, m) => Math.max(n, +m[2]), 0);
        const line = piece(`${v.kind} ${last + 1}` + (v.text.trim() ? ': ' + v.text.trim() : ''), { italic: true, align: 'center', size: 10 });
        const box = cellOf(at)?.closest('table') ?? at;
        v.kind === 'Bảng' ? box.before(line) : box.after(line);
        caretAt(line, true);
        commit('insert');
    }, 'Chèn');
}

// ---- Trang bìa, hộp chữ, phần nhanh, chữ to đầu đoạn ----

function piece(text, { size, bold, italic, color, align, top, font } = {}) {
    const p = newPara();
    if (text) {
        const span = document.createElement('span');
        span.textContent = text;
        if (size) span.style.fontSize = size + 'pt';
        if (bold) span.style.fontWeight = 'bold';
        if (italic) span.style.fontStyle = 'italic';
        if (color) span.style.color = color;
        if (font) span.style.fontFamily = JSON.stringify(font);
        p.replaceChildren(span);
    }
    if (align) p.style.textAlign = align;
    if (top !== undefined) p.style.marginTop = top + 'pt';
    return p;
}

/** Đặt các khối vào sau đoạn có con trỏ. */
function placeBlocks(blocks, caret) {
    const p = paraOf(ready().startContainer);
    p.after(...blocks);
    if (blocks.at(-1).nodeName !== 'P' && blocks.at(-1).nextElementSibling?.nodeName !== 'P') blocks.at(-1).after(newPara());
    if (isBlank(p) && !('sect' in p.dataset)) p.remove();
    caret ??= blocks.at(-1).nodeName === 'P' ? blocks.at(-1) : blocks.at(-1).nextElementSibling;
    caretAt(caret, true);
    commit('insert');
    reveal();
}

const today = () => { const d = new Date(); return `ngày ${String(d.getDate()).padStart(2, '0')} tháng ${String(d.getMonth() + 1).padStart(2, '0')} năm ${d.getFullYear()}`; };

function coverDialog() {
    ask('Trang bìa', [
        { id: 'look', label: 'Mẫu', type: 'select', value: 'simple', options: [['simple', 'Đơn giản'], ['band', 'Dải màu'], ['report', 'Báo cáo, tiểu luận']] },
        { id: 'org', label: 'Đơn vị, trường', type: 'text' }, { id: 'title', label: 'Tên tài liệu', type: 'text' }, { id: 'sub', label: 'Phụ đề', type: 'text' }, { id: 'who', label: 'Người viết', type: 'text', value: author }, { id: 'when', label: 'Ngày', type: 'text', value: today() },
    ], v => {
        if (!v.title.trim()) return 'Hãy gõ tên tài liệu.';
        const h = page.h - page.top - page.bottom, center = v.look === 'simple' ? 'left' : 'center', blue = '#1F3864', blocks = [];
        if (v.org) blocks.push(piece(v.org.toUpperCase(), { size: 14, bold: true, align: center }));
        const title = piece(v.title, { size: 32, bold: true, color: v.look === 'band' ? '#FFFFFF' : blue, align: center, top: v.look === 'band' ? 24 : h * 0.26 });
        if (v.look === 'band') {
            const table = makeTable([room()], 1), cell = table.querySelector('td'), sub = piece(v.sub, { size: 16, color: '#FFFFFF', align: center });
            cell.replaceChildren(title, sub);
            sub.style.marginBottom = '24pt';
            paintCell(cell, blue.slice(1));
            blocks.push(piece('', { top: h * 0.2 }), table);
        } else {
            blocks.push(title);
            if (v.sub) blocks.push(piece(v.sub, { size: 16, color: '#595959', align: center }));
            if (v.look === 'report') { setBorder(title, 'top'); setBorder(blocks.at(-1), 'bottom'); }
        }
        blocks.push(piece(v.who, { size: 14, align: center, top: h * 0.22 }), piece(v.when, { size: 12, italic: true, align: center }));
        const pb = document.createElement('span');
        [pb.className, pb.contentEditable] = ['pb', 'false'];
        blocks.at(-1).append(pb);
        root.prepend(...blocks);
        if (blocks.at(-1).nextElementSibling === null) root.append(newPara());
        caretAt(blocks.at(-1).nextElementSibling);
        commit('insert');
        scrollTo(0, 0);
    }, 'Chèn');
}

function paintCell(cell, color) {
    cell.dataset.fill = color;
    cell.style.background = '#' + color;
}

function textBox() {
    const table = makeTable([200], 1);
    placeBlocks([table], table.querySelector('td p'));
}

function bareTable(widths, rows) {
    const table = makeTable(widths, rows.length);
    table.querySelectorAll('td').forEach((c, i) => {
        c.style.border = '0';
        c.style.outline = '1px dotted var(--faint)';
        c.dataset.bd = '';
        c.replaceChildren(...rows[Math.floor(i / widths.length)][i % widths.length]);
    });
    return table;
}

const center = (text, more) => piece(text, { align: 'center', ...more });
const PARTS = {
    motto: () => [bareTable([room() * 0.42, room() * 0.58], [[[center('TÊN CƠ QUAN', { bold: true }), center('Số: …/…')], [center('CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM', { bold: true }), center('Độc lập - Tự do - Hạnh phúc', { bold: true }), center(today().replace('ngày', '…, ngày'), { italic: true })]]])],
    sign: () => [bareTable([room() / 2, room() / 2], [[[piece('Nơi nhận:', { bold: true, italic: true }), piece('- Như trên;', { size: 10 }), piece('- Lưu: VT.', { size: 10 })], [center('CHỨC VỤ NGƯỜI KÝ', { bold: true }), center('(Ký, ghi rõ họ tên)', { italic: true }), piece(''), piece(''), center('Họ và tên', { bold: true })]]])],
    both: () => [bareTable([room() / 2, room() / 2], [['ĐẠI DIỆN BÊN A', 'ĐẠI DIỆN BÊN B'].map(t => [center(t, { bold: true }), center('(Ký, ghi rõ họ tên)', { italic: true }), piece(''), piece('')])])],
};

function signDialog() {
    ask('Dòng chữ ký', [{ id: 'who', label: 'Tên người ký', type: 'text', value: author }, { id: 'role', label: 'Chức vụ', type: 'text' }], v => {
        const line = piece('✕', { top: 36 }), under = piece(v.who, { bold: true });
        setBorder(line, 'bottom');
        line.style.marginRight = Math.max(0, room() - 200) + 'pt';
        placeBlocks([line, under, ...(v.role ? [piece(v.role)] : [])]);
    }, 'Chèn');
}

function dropCap(lines) {
    let p = paraOf(ready().startContainer);
    if (!p.dataset.drop && p.previousElementSibling?.dataset.drop) p = p.previousElementSibling;
    if (p.dataset.drop) { // đang có: trả chữ về đầu đoạn
        const next = p.nextElementSibling;
        if (next?.nodeName === 'P') {
            p.querySelectorAll('span').forEach(s => s.style.removeProperty('font-size'));
            next.prepend(...p.childNodes);
            p.remove();
            p = next;
            join(p);
        } else {
            delete p.dataset.drop;
        }
    }
    if (lines) {
        const walker = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
        let text = walker.nextNode();
        while (text && (!text.data.replaceAll(ZW, '').trim() || text.parentElement.closest('.k, .z'))) text = walker.nextNode();
        if (!text) return warn('Đoạn này chưa có chữ.');
        const start = text.data.search(/[^\s\u200B]/), letter = [...text.data.slice(start).normalize('NFC')][0], line = parseFloat(getComputedStyle(p).lineHeight) / PX, cap = p.cloneNode(false), span = text.parentElement.closest('span')?.cloneNode(false) ?? document.createElement('span');
        const size = [...new Intl.Segmenter('vi').segment(text.data.slice(start))][0].segment.length;
        text.data = text.data.slice(0, start) + text.data.slice(start + size);
        for (const key of ['num', 'lvl', 'marker', 'id', 'sect']) { if (key === 'id' && cap.dataset.id) cap.dataset.base = cap.dataset.id; delete cap.dataset[key]; }
        span.textContent = letter;
        cap.append(span);
        cap.dataset.drop = lines;
        [cap.style.marginBottom, cap.style.marginTop, cap.style.textIndent] = ['0pt', '0pt', '0pt'];
        setLine(cap, 'e' + Math.round(line * lines * 20));
        applyTo(span, 'z', Math.round(line * lines * 1.9) / 2);
        p.before(cap);
        if (isBlank(p)) hold(p);
    }
    caretAt(p);
    commit('format');
}

function videoDialog() {
    ask('Video trực tuyến', [{ id: 'url', label: 'Địa chỉ video', type: 'text', hint: 'https://…' }, { id: 'text', label: 'Tên video', type: 'text' }], v => {
        const url = address(v.url);
        if (!url || !/^https?:/i.test(url)) return 'Địa chỉ chưa đúng.';
        select(ready().endContainer, range().endOffset);
        setLink(url, '▶ ' + (v.text.trim() || url));
    }, 'Chèn');
}

// ---- Thiết kế: đổi cả tài liệu một lần ----

/** Gộp các bước vừa làm thành một bước hoàn tác. */
function asOne(work) {
    const before = at;
    work();
    if (at > before + 1) { history.splice(before + 1, at - before - 1); at = before + 1; }
}

/** @param look { font, title: phông tiêu đề, color: màu tiêu đề } */
function theme(look) {
    const every = paras();
    for (const p of every) {
        const isTitle = levelOfHeading(p) > 0, font = isTitle ? look.title ?? look.font : look.font, all = document.createRange();
        all.selectNodeContents(p);
        const nodes = textsIn(all);
        if (!nodes.length) nodes.push(...p.querySelectorAll('br'));
        for (const n of nodes) {
            if (font) applyTo(isolate(n), 'f', font);
            if (look.color && isTitle) applyTo(isolate(n), 'c', look.color);
        }
        join(p);
    }
    if (look.color && !headings().length) warn('Màu này dành cho tiêu đề; tài liệu chưa có đoạn nào kiểu Đầu đề.');
    commit('format');
}

function spaceAll([before, after, line]) {
    for (const p of paras()) {
        if (p.dataset.drop) continue;
        [p.style.marginTop, p.style.marginBottom] = [before + 'pt', after + 'pt'];
        setLine(p, 'a' + Math.round(line * 240));
    }
    commit('format');
}

function fontDialog() {
    const r = ready(), now = seen(r.startContainer.nodeType === 3 ? r.startContainer : paraOf(r.startContainer)), old = {
        f: now.f, z: now.z, b: !!now.b, i: !!now.i, u: now.u ? now.us || 'single' : '', c: '#' + (now.c || '000000'), s: !!now.s, v: now.v || '', cp: !!now.cp, sc: !!now.sc, sp: now.sp || 0 };
    ask('Phông chữ', [
        { id: 'f', label: 'Phông', type: 'text', value: old.f }, { id: 'z', label: 'Cỡ', type: 'number', value: old.z, min: 1, max: 400 }, { id: 'b', label: 'Đậm', type: 'check', value: old.b }, { id: 'i', label: 'Nghiêng', type: 'check', value: old.i },
        { id: 'c', label: 'Màu chữ', type: 'color', value: old.c }, { id: 'u', label: 'Gạch chân', type: 'select', value: old.u, options: [['', 'Không'], ['single', 'Nét đơn'], ['double', 'Nét đôi'], ['dotted', 'Nét chấm'], ['dashed', 'Nét đứt'], ['wavy', 'Lượn sóng']] },
        { id: 's', label: 'Gạch ngang', type: 'check', value: old.s }, { id: 'v', label: 'Chỉ số', type: 'select', value: old.v, options: [['', 'Không'], ['super', 'Chỉ số trên'], ['sub', 'Chỉ số dưới']] },
        { id: 'cp', label: 'Toàn chữ hoa', type: 'check', value: old.cp }, { id: 'sc', label: 'Chữ hoa nhỏ', type: 'check', value: old.sc }, { id: 'sp', label: 'Giãn chữ', type: 'number', value: old.sp, unit: 'pt', min: -10, max: 50 },
    ], v => {
        if (!v.f.trim() || v.z === null) return 'Hãy ghi phông và cỡ chữ.';
        asOne(() => {
            for (const key of Object.keys(old)) {
                if (key === 'c' ? v.c.toUpperCase() === old.c.toUpperCase() : (v[key] ?? 0) === old[key]) continue;
                if (key === 'u') v.u ? format('us', v.u === 'single' ? '' : v.u) : format('u', false);
                else format(key, key === 'c' ? v.c.slice(1).toUpperCase() : key === 'f' ? v.f.trim() : key === 'sp' ? v.sp ?? 0 : v[key]);
            }
        });
    });
}

// ---- Xem lại: đi qua các chú thích, đọc to ----

const commentIds = () => [...new Set([...root.querySelectorAll('.z.cs[data-cm]')].map(m => m.dataset.cm))].filter(id => comments[id]);

/** Chú thích ở chỗ con trỏ. */
function commentHere() {
    const r = range();
    return r && commentIds().find(id => { const s = spanOfComment(id); return s && s.comparePoint(r.startContainer, r.startOffset) === 0; });
}

function commentStep(by) {
    const ids = commentIds();
    if (!ids.length) return warn('Tài liệu chưa có chú thích.');
    const now = ids.indexOf(commentHere()), r = range();
    let next = now + by;
    if (now < 0) { const after = ids.findIndex(id => spanOfComment(id)?.comparePoint(r.startContainer, r.startOffset) === -1); next = by > 0 ? after < 0 ? 0 : after : (after < 0 ? ids.length : after) - 1; }
    const to = spanOfComment(ids[(next + ids.length) % ids.length]);
    if (talk.hidden) togglePane(talk);
    if (!to) return;
    select(to.startContainer, to.startOffset, to.endContainer, to.endOffset);
    reveal();
}

function commentDrop() {
    const id = commentHere();
    id ? dropComment(id) : warn('Hãy đặt con trỏ vào chữ có chú thích trước.');
}

// ---- Soát lỗi chữ tiếng Việt: chạy ngay trên máy, không cần mạng ----

// Vần có trong tiếng Việt, đã bỏ dấu thanh.
const RIMES = new Set(`a ac ach ai am an ang anh ao ap at au ay ăc ăm ăn ăng ăp ăt âc âm ân âng âp ât âu ây e ec em en eng eo ep et ê êch êm ên ênh êp êt êu
i ich im in inh ip it iu ia iêc iêm iên iêng iêp iêt iêu o oc oi om on ong op ot oong ooc oa oac oach oai oam oan oang oanh oao oap oat oay oăc oăm oăn oăng oăt oe oen oeo oet oem
ô ôc ôi ôm ôn ông ôp ôt ơ ơi ơm ơn ơp ơt u uc ui um un ung up ut ua uôc uôi uôm uôn uông uôt uê uêch uênh uy uych uynh uyt uyn uyu uyp uya uyên uyêt uơ uân uâng uât uây
ư ưa ưc ưi ưm ưn ưng ưt ưu ươc ươi ươm ươn ương ươp ươt ươu y ynh ych yt yêm yên yêt yêu yêng`.split(/\s+/));
const ONSETS = ['ngh', 'ch', 'gh', 'gi', 'kh', 'ng', 'nh', 'ph', 'qu', 'th', 'tr', 'b', 'c', 'd', 'đ', 'g', 'h', 'k', 'l', 'm', 'n', 'p', 'r', 's', 't', 'v', 'x', ''];
const TONES = /[\u0300\u0301\u0303\u0309\u0323]/g;
const LOAN = new Set(['đắk', 'lắk', 'đăk', 'lăk']);
const TWICE = 'là của và các những được trong với cho một thì mà bị đã sẽ đang tại theo để này khi nếu về ở không có đến từng do bởi như cũng'.split(' ').join('|');
const USUAL = { ghành: 'ngành', nghành: 'ngành', đươc: 'được', nươc: 'nước', viêc: 'việc', môt: 'một', biêt: 'biết', trươc: 'trước', cac: 'các', thưc: 'thực', quôc: 'quốc', viêt: 'việt', đăt: 'đặt', nhât: 'nhất', chât: 'chất', xuât: 'xuất', thiêt: 'thiết', tiêp: 'tiếp', hơp: 'hợp', câp: 'cấp', kêt: 'kết', măt: 'mặt', đât: 'đất', tât: 'tất', rât: 'rất' };

/** Tách một chữ thành phụ âm đầu, vần và dấu thanh; không phải tiếng Việt thì trả về null. */
function syllable(word) {
    const spread = word.toLowerCase().normalize('NFD'), tones = spread.match(TONES) ?? [], bare = spread.replace(TONES, '').normalize('NFC');
    if (tones.length > 1) return null;
    for (const onset of ONSETS) {
        if (!bare.startsWith(onset)) continue;
        const rime = bare.slice(onset.length), front = /^[eêi]/.test(rime);
        if (!RIMES.has(rime)) continue;
        if ((onset === 'k' && !front && rime[0] !== 'y') || (onset === 'c' && (front || rime[0] === 'y'))) continue;
        if ((onset === 'gh' || onset === 'ngh') ? !front : onset === 'ng' ? front : onset === 'g' && /^[eê]/.test(rime)) continue;
        if (/^y(nh|ch|t)$/.test(rime) && onset !== 'qu') continue;
        if (/^yê/.test(rime) && onset && onset !== 'qu') continue;
        if (/(c|ch|p|t)$/.test(rime) && tones[0] !== '\u0301' && tones[0] !== '\u0323') continue;
        return { onset, rime, tone: tones[0] ?? '' };
    }
    return null;
}

/** Ghép lại thành chữ, đặt dấu thanh đúng chỗ. */
function spell(onset, rime, tone) {
    const vowels = [...rime.matchAll(/[aăâeêioôơuưy]/g)].map(m => m.index), marked = vowels.filter(i => /[ăâêôơư]/.test(rime[i]));
    const last = vowels.at(-1), closed = last < rime.length - 1;
    const spot = marked.length ? marked.at(-1) : closed || /^(oa|oe|uy)$/.test(rime) ? last : vowels.length === 3 ? vowels[1] : vowels[0];
    return onset + (rime.slice(0, spot + 1) + tone).normalize('NFC') + rime.slice(spot + 1);
}

const likeCase = (from, to) => from.length > 1 && from === from.toUpperCase() ? to.toUpperCase() : from[0] !== from[0].toLowerCase() ? to[0].toUpperCase() + to.slice(1) : to;

/** Những chữ đúng gần nhất với một chữ viết sai. */
function guesses(word) {
    const low = word.toLowerCase().normalize('NFC');
    if (USUAL[low]) return [USUAL[low]];
    const spread = low.normalize('NFD'), tones = spread.match(TONES) ?? [], tone = tones[0] ?? '', bare = spread.replace(TONES, '').normalize('NFC'), found = new Set();
    const attempt = (text, t = tone) => { const s = syllable((text[0] ?? '') + t + text.slice(1)) ?? null; if (s) found.add(spell(s.onset, s.rime, s.tone)); };
    for (const [from, to] of [[/^ngh/, 'ng'], [/^ng(?!h)/, 'ngh'], [/^gh/, 'g'], [/^g(?!h)/, 'gh'], [/^k(?!h)/, 'c'], [/^c(?!h)/, 'k'], ['uơ', 'ươ'], ['ưo', 'ươ'], ['uo', 'ươ'], ['uo', 'uô'], ['ie', 'iê'], ['ye', 'yê']]) {
        if (bare.search(from) >= 0) attempt(bare.replace(from, to));
    }
    if (tones.length > 1) for (const t of new Set(tones)) attempt(bare, t);
    if (!found.size && /(c|ch|p|t)$/.test(bare)) for (const t of ['\u0301', '\u0323']) attempt(bare, t);
    if (!found.size) for (let i = 1; i < low.length; i++) if (syllable(low.slice(0, i)) && syllable(low.slice(i))) found.add(low.slice(0, i) + ' ' + low.slice(i));
    if (!found.size) for (let i = 0; i < bare.length; i++) if (bare[i] === bare[i + 1]) attempt(bare.slice(0, i) + bare.slice(i + 1));
    if (!found.size) for (let i = 0; i < bare.length - 1; i++) attempt(bare.slice(0, i) + bare[i + 1] + bare[i] + bare.slice(i + 2));
    return [...found].slice(0, 3);
}

/** Chữ mượn viết liền như "ôtô", "kilôgam": không có dấu thanh và cắt được thành các tiếng. */
const isLoan = low => LOAN.has(low) || (!low.normalize('NFD').match(TONES) && !syllable(low + '\u0301') && /^([bcdđghklmnprstvx]{0,3}[aăâeêioôơuưy]{1,2}[cmnprt]?){2,}$/.test(low));

/** Các lỗi trong một đoạn: { at, end, why, fixes }. */
function faults(text) {
    const found = [], add = (at, length, why, ...fixes) => { if (!found.some(f => at < f.end && f.at < at + length)) found.push({ at, end: at + length, why, fixes }); };
    for (const m of text.matchAll(/[\p{L}\p{M}]+/gu)) {
        const word = m[0], low = word.toLowerCase().normalize('NFC'), before = text[m.index - 1] ?? '', next = text[m.index + word.length] ?? '';
        if (!/[đăâêôơư\u0300-\u0323]/.test(low.normalize('NFD') + low) || /[fjwz]/.test(low) || /[\d/_@\\.]/.test(before) || /[\d/_@\\]/.test(next)) continue;
        if (!/[aăâeêioôơuưy]/.test(low.normalize('NFD')) || (word.length < 6 && word === word.toUpperCase() && !/[\u0300-\u0323]/.test(low.normalize('NFD')))) continue;
        const s = syllable(word);
        if (s) {
            const right = spell(s.onset, s.rime, s.tone);
            if (low !== right && !/^(oa|oe|uy)$/.test(s.rime)) add(m.index, word.length, 'Đặt sai chỗ dấu', likeCase(word, right));
            else if (/^\p{Lu}{2}\p{Ll}+$/u.test(word.normalize('NFC'))) add(m.index, word.length, 'Viết hoa nhầm', word[0] + word.slice(1).toLowerCase());
        } else if (!isLoan(low)) {
            add(m.index, word.length, 'Sai chính tả', ...guesses(word).map(g => likeCase(word, g)));
        }
    }
    for (const m of text.matchAll(new RegExp(`(?<![\\p{L}\\p{M}-])(${TWICE})( +)\\1(?![\\p{L}\\p{M}-])`, 'giu'))) add(m.index, m[0].length, 'Lặp chữ', m[1]);
    for (const m of text.matchAll(/(?<=[\p{L}\p{M}\d,;)”"]) {2,3}(?=[\p{L}\d(“"])/gu)) add(m.index, m[0].length, 'Thừa dấu cách', ' ');
    for (const m of text.matchAll(/(?<=[\p{L}\p{M}\d)”"]) {1,2}(?=[,;:!?.](\s|$))/gu)) add(m.index, m[0].length, 'Thừa dấu cách trước dấu câu', '');
    for (const m of text.matchAll(/(?<=[\p{L}\p{M}]{2})[,;!?](?=\p{L})|(?<=(?<![\p{L}\p{M}.@/])[\p{Ll}\p{M}]{2,})\.(?=\p{Lu}\p{Ll})/gu)) {
        const token = /\S*$/.exec(text.slice(0, m.index))[0] + /^\S*/.exec(text.slice(m.index))[0];
        if (!/[@/\\=&]|www/.test(token)) add(m.index, 1, 'Thiếu dấu cách sau dấu câu', m[0] + ' ');
    }
    for (const m of text.matchAll(/(?<=(?<![\p{L}\p{M}.])\p{Ll}[\p{Ll}\p{M}]+[.!?] )\p{Ll}/gu)) {
        if (!/(?:^|\s)(tr|vd|tp|ths|ts|gs|nxb|st|kg|cm|mm|km)\. $/i.test(text.slice(0, m.index))) add(m.index, 1, 'Chưa viết hoa đầu câu', m[0].toUpperCase());
    }
    return found.sort((a, b) => a.at - b.at);
}

const proof = $('proof'), skipped = new Set();
let errors = [], proofing = 0;

/** Chữ của một đoạn, bỏ ký tự ẩn, kèm cách tìm lại chỗ của từng ký tự. */
function plainOf(p) {
    const at = [];
    let text = '';
    const put = (c, n, i) => { text += c; at.push([n, i]); };
    const walk = el => {
        for (const n of el.childNodes) {
            if (n.nodeType === 3) { for (let i = 0; i < n.length; i++) if (n.data[i] !== ZW) put(n.data[i], n, i); }
            else if (n.nodeType === 1) {
                if (n.classList.contains('z')) continue;
                if (isLocked(n) || n.nodeName === 'BR' || n.nodeName === 'IMG') put('\uFFFC', null, 0); else walk(n);
            }
        }
    };
    walk(p);
    return { text, at };
}

function findErrors() {
    errors = [];
    for (const p of paras()) {
        const { text, at } = plainOf(p);
        for (const f of faults(text)) {
            const word = text.slice(f.at, f.end), [a, i] = at[f.at], [b, j] = at[f.end - 1];
            if (!a || !b || skipped.has(f.why + word.toLowerCase())) continue;
            const r = document.createRange();
            r.setStart(a, i);
            r.setEnd(b, j + 1);
            errors.push({ ...f, word, r, left: text.slice(Math.max(0, f.at - 24), f.at), right: text.slice(f.end, f.end + 24) });
        }
    }
}

function fixErrors(list) {
    [...list].reverse().forEach(([e, text]) => swap(e.r, text));
    commit('replace');
    showProof();
}

function showProof() {
    clearTimeout(proofing);
    if (proof.hidden) { errors = []; CSS.highlights?.set('proof', new Highlight()); return; }
    findErrors();
    CSS.highlights?.set('proof', new Highlight(...errors.map(e => e.r)));
    const button = (name, act) => {
        const b = document.createElement('button');
        [b.type, b.textContent] = ['button', name];
        b.onclick = e => { e.stopPropagation(); act(); };
        return b;
    };
    const make = (tag, text) => { const el = document.createElement(tag); el.textContent = text; return el; };
    const sure = errors.filter(e => e.fixes.length === 1), top = [make('small', errors.length ? `Có ${errors.length} chỗ cần xem` : 'Không thấy lỗi nào.')];
    if (sure.length > 1) {
        const all = button(`Sửa hết ${sure.length} chỗ có một cách sửa`, () => {
            const n = sure.length;
            fixErrors(sure.map(e => [e, e.fixes[0]]));
            post({ type: 'info', text: `Đã sửa ${n} chỗ. Bấm Ctrl+Z để hoàn tác.` });
        });
        all.className = 'all';
        top.push(all);
    }
    const cards = errors.slice(0, 200).map(e => {
        const card = document.createElement('div'), text = document.createElement('p'), bar = document.createElement('div');
        text.append(e.left, make('mark', e.word.trim() ? e.word : e.word.replaceAll(' ', '␣')), e.right);
        for (const fix of e.fixes) {
            const name = e.why.startsWith('Thừa') ? 'Bỏ dấu cách' : e.why.startsWith('Thiếu') ? 'Thêm dấu cách' : fix;
            const b = button(name, () => fixErrors([[e, fix]]));
            b.className = 'fix';
            bar.append(b);
        }
        bar.append(button('Bỏ qua', () => { skipped.add(e.why + e.word.toLowerCase()); showProof(); }));
        card.append(make('small', e.why), text, bar);
        card.onclick = () => { select(e.r.startContainer, e.r.startOffset, e.r.endContainer, e.r.endOffset); reveal(); };
        return card;
    });
    if (errors.length > cards.length) cards.push(make('small', `Còn ${errors.length - cards.length} chỗ nữa, sửa bớt thì hiện tiếp.`));
    proof.lastElementChild.replaceChildren(...top, ...cards, make('small', 'Phần này bắt chữ viết sai, thừa thiếu dấu cách, lặp chữ, quên viết hoa. Chữ viết đúng nhưng dùng sai nghĩa thì nhờ Trợ lý AI đọc lại.'));
}

proof.querySelector('button').onclick = () => togglePane(proof);

function speak() {
    if (speechSynthesis.speaking) return speechSynthesis.cancel();
    const r = ready(), all = paras(), text = r.collapsed ? all.slice(all.indexOf(paraOf(r.startContainer))).map(p => p.textContent) : getSelection().toString().split('\n');
    const voice = speechSynthesis.getVoices().find(v => v.lang.startsWith('vi'));
    if (!voice) post({ type: 'info', text: 'Máy chưa có giọng đọc tiếng Việt. Thêm trong Cài đặt Windows, mục Giọng nói.' });
    for (const line of text.map(t => t.replaceAll(ZW, '').trim()).filter(Boolean)) {
        const say = new SpeechSynthesisUtterance(line);
        if (voice) [say.voice, say.lang] = [voice, voice.lang];
        speechSynthesis.speak(say);
    }
}

function keysDialog() {
    ask('Phím tắt', ['Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+P: tạo mới, mở, lưu, in', 'Ctrl+Z, Ctrl+Y: hoàn tác, làm lại', 'Ctrl+B, Ctrl+I, Ctrl+U: đậm, nghiêng, gạch chân', 'Ctrl+D: hộp Phông chữ', 'Ctrl+] và Ctrl+[: tăng, giảm cỡ chữ', 'Shift+F3: đổi chữ hoa, thường', 'Ctrl+L, E, R, J: căn trái, giữa, phải, đều', 'Tab, Shift+Tab: xuống, lên một cấp thụt lề', 'Ctrl+Shift+L: gạch đầu dòng', 'Ctrl+Enter: ngắt trang', 'Ctrl+K: liên kết', 'Ctrl+F, Ctrl+H: tìm, thay thế', 'Ctrl+Alt+M: chú thích; Ctrl+Alt+F: cước chú', 'Ctrl+Shift+V: dán chỉ lấy chữ', 'F11: toàn màn hình'].map(label => ({ type: 'info', label })));
}

// ---- Nối với phần mềm ----

function run(name, value) {
    switch (name) {
        case 'bold': return toggle('b');
        case 'italic': return toggle('i');
        case 'underline': return toggle('u');
        case 'strike': return toggle('s');
        case 'raise': return format('v', value);
        case 'font': return format('f', value);
        case 'size': return format('z', +value);
        case 'step': return format('step', value);
        case 'color': return format('c', value);
        case 'highlight': return format('h', value);
        case 'clear': return format('clear');
        case 'align': return paragraphs(p => p.style.textAlign = value);
        case 'line': return paragraphs(p => setLine(p, value));
        case 'before': return paragraphs(p => p.style.marginTop = value + 'pt');
        case 'after': return paragraphs(p => p.style.marginBottom = value + 'pt');
        case 'style': return paragraphs(p => setStyle(p, value));
        case 'list': return list(value);
        case 'indent': return indent(value);
        case 'table': return insertTable(value[0], value[1]);
        case 'edit': return tableDo(value);
        case 'break': return insertBreak();
        case 'text': return void document.execCommand('insertText', false, value);
        case 'plain': return pasteText(value);
        case 'case': return changeCase(value);
        case 'caps': return toggle(value === 'small' ? 'sc' : 'cp');
        case 'under': return format('us', value);
        case 'spacing': return format('sp', value);
        case 'painter': return togglePainter();
        case 'border': return drawBorders(value);
        case 'borderDialog': return borderDialog();
        case 'grid': root.classList.toggle('nogrid'); return tell();
        case 'shade': return paragraphs(p => setShade(p, value));
        case 'paragraph': return paragraphDialog();
        case 'sort': return sort();
        case 'listAs': return listAs(value);
        case 'restart': return restartList(value);
        case 'link': return linkDialog();
        case 'unlink': return unlink();
        case 'symbol': return symbolDialog();
        case 'date': return dateDialog();
        case 'rule': return insertRule();
        case 'blank': return insertBlank();
        case 'footnote': return footnoteDialog();
        case 'toc': return toc();
        case 'comment': return commentDialog();
        case 'nav': return togglePane(nav);
        case 'talk': return togglePane(talk);
        case 'marks': root.classList.toggle('marks'); return tell();
        case 'paper': return paper(value);
        case 'landscape': return orient(value);
        case 'margins': return margins(value);
        case 'columns': return change({ cols: value });
        case 'pageBorder': return change({ border: value });
        case 'pageColor': return change({ color: value ?? '' });
        case 'watermark': return watermarkDialog();
        case 'page': return pageDialog();
        case 'header': return headerDialog(value);
        case 'number': return pageNumber(value);
        case 'merge': return mergeCells();
        case 'split': return splitCell();
        case 'cellShade': return cellShade(value);
        case 'cellBorder': return cellBorder(value);
        case 'cellAlign': return cellAlign(value);
        case 'even': return evenColumns();
        case 'headRow': return headRow();
        case 'tableDialog': return tableDialog();
        case 'tableLook': return tableLook(value);
        case 'sum': return sum();
        case 'toText': return tableToText();
        case 'toTable': return textToTable();
        case 'count': return countDialog();
        case 'draw': return drawDialog(value.kind, value);
        case 'math': return mathDialog();
        case 'bookmark': return bookmarkDialog();
        case 'cross': return crossDialog();
        case 'caption': return captionDialog();
        case 'cover': return coverDialog();
        case 'textBox': return textBox();
        case 'part': return placeBlocks(PARTS[value]());
        case 'sign': return signDialog();
        case 'dropCap': return dropCap(value);
        case 'video': return videoDialog();
        case 'theme': return theme(value);
        case 'spaceAll': return spaceAll(value);
        case 'fontDialog': return fontDialog();
        case 'left': return paragraphs(p => p.style.marginLeft = value * CM + 'pt');
        case 'right': return paragraphs(p => p.style.marginRight = value * CM + 'pt');
        case 'commentStep': return commentStep(value);
        case 'commentDrop': return commentDrop();
        case 'speak': return speak();
        case 'proof': return togglePane(proof);
        case 'insert': return insertText(value);
        case 'keys': return keysDialog();
        case 'print': printRules(); return void setTimeout(print);
        case 'undo': return travel(-1);
        case 'redo': return travel(1);
        case 'all': return select(root, 0, root, root.childNodes.length);
        case 'find': return openFind(value);
        case 'zoom': return setZoom(value);
        case 'dark': return void document.documentElement.classList.toggle('dark', value);
    }
}

function open(data) {
    observer.disconnect();
    ({ nums, styles, plain } = data);
    setup = { ...setup, ...data.setup, page: data.page };
    base = JSON.parse(JSON.stringify(setup));
    page = setup.page;
    [comments, author] = [data.comments ?? {}, data.author ?? ''];
    [gallery, fonts] = [data.gallery ?? [], data.fonts ?? []];
    notes = JSON.stringify(comments);
    dialog.hidden = true;
    [media, session, serial] = [{}, data.session, 0];
    $('css').textContent = data.css;
    root.innerHTML = data.html;
    for (const img of root.querySelectorAll('img[data-src]')) {
        const m = data.images[img.dataset.src];
        if (m) img.src = urls[img.dataset.src] ??= URL.createObjectURL(new Blob([Uint8Array.from(atob(m.data), c => c.charCodeAt(0))], { type: m.type }));
    }
    root.querySelectorAll('td[data-dg]').forEach(drawSlants);
    remember();
    known = [...new Set([...root.querySelectorAll('.z[data-cm]')].map(m => m.dataset.cm))];
    sheets.replaceChildren();
    setPage();
    observer.observe(root, { subtree: true, childList: true, characterData: true, attributes: true });
    [history, at, version] = [[], -1, 0];
    commit('open');
    scrollTo(0, 0);
    savedVersion = data.dirty ? -1 : history[at].version;
    showTalk();
    if (data.note) {
        $('note').firstElementChild.textContent = data.note;
        $('note').hidden = false;
    }
    root.focus();
    caretAt(root.firstElementChild);
    document.fonts?.ready.then(layout);
    tell();
}
$('note').lastElementChild.onclick = () => $('note').hidden = true;

window.word = {
    open, save,
    run(name, value) {
        if (!dialog.hidden) return;
        if (name !== 'find' && name !== 'dark' && name !== 'zoom') root.focus({ preventScroll: true });
        const s = getSelection();
        if (lastRange && root.contains(lastRange.commonAncestorContainer) && !(s.rangeCount && root.contains(s.anchorNode))) {
            s.removeAllRanges();
            s.addRange(lastRange);
        }
        run(name, value);
    },
    picture: (type, data) => insertPictures([new Blob([Uint8Array.from(atob(data), c => c.charCodeAt(0))], { type })]),
    saved(v) { savedVersion = v; tell(); },
    state: status, ai: assistant, printRules,
    busy: () => !dialog.hidden,
    focus: () => root.focus({ preventScroll: true }),
};
window.chrome?.webview?.addEventListener('message', e => { if (e.data.type === 'open') open(e.data); });
addEventListener('resize', layout);
addEventListener('error', e => post({ type: 'fault', text: `${e.message} (${e.lineno}:${e.colno})` }));
addEventListener('unhandledrejection', e => post({ type: 'fault', text: String(e.reason) }));
post({ type: 'ready' });
})();
