'use strict';

/* ------------------------------------------------------------------
   我不是猎神 mockup · state, reachability, sorting & route logic
------------------------------------------------------------------- */

const REACH_COLOR = { same: '#74d7b4', dc: '#83bdf8', xdc: '#c5a5ff', wait: '#efc36d', blocked: '#d49992', inactive: '#7f8ca0' };
const GROUP_ORDER = { ready: 0, wait: 1, blocked: 2, inactive: 3 };
const MODE_ORDER = { same: 0, dc: 1, xdc: 2, wait: 3, blocked: 4, inactive: 5 };
const STATE_ORDER = ['ready', 'wait', 'blocked', 'inactive'];
const CROSS_DC_SEC = 180; // fixed demo allowance for a cross-DC trip
const $$ = (selector, root = document) => Array.from(root.querySelectorAll(selector));

const ui = {
  data: [],
  manualOrder: [],
  removed: new Set(),
  collapsed: { blocked: true, inactive: true },
  tab: 'S',
  filter: 'all',
  sort: 'reach',
  view: 'grid',
  density: 'm',
  query: '',
  selectedId: null,
  clickTimer: null,
  where: { inDuty: false, crossDc: false },
  prefs: {},
  receiveScope: { S: 'dc', A: 'off', B: 'off', FATE: 'off' },
  settingsOpen: false,
  settingsTab: 'general',
  lastModes: new Map(),
  lastSyncAt: Date.now(),
  startedAt: Date.now()
};

function makeRuntime(h, now = Date.now()) {
  return { ...h, ageAt: now, initialAge: h.baseAge, pinned: !!h.pinned, muted: false, isNew: false };
}

function activeHunts() {
  return ui.tab === 'S' ? ui.data.filter(h => !ui.removed.has(h.id)) : [];
}

function ageOf(h) {
  return h.baseAge + Math.max(0, (Date.now() - h.ageAt) / 1000);
}

/* --- formatting -------------------------------------------------- */
function fmtAge(sec) {
  sec = Math.max(0, Math.floor(sec));
  if (sec < 60) return `${sec} 秒前确认`;
  const m = Math.floor(sec / 60), s = sec % 60;
  if (m < 60) return s ? `${m} 分 ${s} 秒前确认` : `${m} 分钟前确认`;
  const hr = Math.floor(m / 60), mm = m % 60;
  return mm ? `${hr} 小时 ${mm} 分前确认` : `${hr} 小时前确认`;
}
function fmtAgo(sec) {
  sec = Math.max(0, Math.floor(sec));
  if (sec < 60) return `${sec} 秒前`;
  const m = Math.floor(sec / 60), s = sec % 60;
  return s ? `${m} 分 ${s} 秒前` : `${m} 分钟前`;
}
function fmtDur(sec) {
  sec = Math.max(0, Math.round(sec));
  if (sec < 60) return `${sec} 秒`;
  const m = Math.floor(sec / 60), s = sec % 60;
  return s ? `${m} 分 ${s} 秒` : `${m} 分钟`;
}
function fmtClock(sec) {
  sec = Math.max(0, Math.round(sec));
  const m = Math.floor(sec / 60), s = sec % 60;
  return `${m}:${String(s).padStart(2, '0')}`;
}
function timeOfDay(ts) {
  return new Date(ts).toLocaleTimeString('zh-CN', { hour12: false, hour: '2-digit', minute: '2-digit', second: '2-digit' });
}
function normQuery(q) {
  return String(q || '').trim().toLowerCase().replace(/\s+/g, '');
}
function esc(s) {
  return String(s).replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch]));
}
function getHunt(id) {
  return ui.data.find(h => h.id === id) || null;
}
function searchHaystack(h) {
  return normQuery([h.name, h.en, h.zone, h.world, h.dc, EXPANSION_NAME[h.exp], `${h.rank}级`, h.rank === 'S' ? 'S级 恶名精英' : ''].join(' '));
}

/* --- "可去" reach engine ----------------------------------------- */
function referenceEta(h) {
  if (h.world === CURRENT.world) return h.travelSec;
  if (h.dc === CURRENT.dc) return h.travelSec + h.visitQueue;
  return h.travelSec + h.visitQueue + CROSS_DC_SEC;
}
function pulledTail(h) {
  return h.hp < 100 ? ` 目标已开怪（${h.hp}% HP），按当前信息仍可按此路线尝试。` : '';
}
function readyResult(mode, label, total, reason) {
  return {
    mode, group: 'ready', label,
    etaText: `≈ ${fmtClock(total)}`, etaSec: Math.round(total), reason
  };
}
function waitResult(reason, etaText, reasonText) {
  return {
    mode: 'wait', group: 'wait', label: '待确认',
    etaText, etaSec: Math.round(reason), reason: reasonText
  };
}

function reachOf(h) {
  if (h.active === false) {
    return {
      mode: 'inactive', group: 'inactive', label: '暂无情报', etaText: '等待目击', etaSec: null,
      reason: '本轮尚未收到这只 S 级的存活目击。它仍保留在全量 S 级图鉴里；一旦中继收到上报，就会立即按可去规则重算。'
    };
  }
  const age = ageOf(h);

  if (ui.where.inDuty) {
    return {
      mode: 'blocked', group: 'blocked', label: '去不了', etaText: '副本中', etaSec: null,
      reason: '你当前在副本中，出发路线已暂停。离开副本后，这只 S 级会立即重新判定。'
    };
  }

  const sameWorld = h.world === CURRENT.world;
  const sameDc = h.dc === CURRENT.dc;
  const total = referenceEta(h);

  if (sameWorld) {
    if (age <= 90) {
      return readyResult('same', '可去 · 同服', total,
        `你与目标同服，无已知阻挡。按当前路线估算约 ${fmtDur(total)} 到达，最后确认在 ${fmtAge(age)}。${pulledTail(h)}`);
    }
    return waitResult(total, '情报过期',
      `最后确认在 ${fmtAge(age)}，超过同服的 90 秒新鲜度阈值。路线仍然存在，但先刷新确认再出发。`);
  }

  if (sameDc) {
    if (h.visitQueue > 120) {
      return waitResult(total, '排队偏长',
        `访问 ${h.world} 的跨服排队估算约 ${fmtDur(h.visitQueue)}，超过 2 分钟的稳妥范围。先确认队伍是否还在移动。`);
    }
    if (age <= 75) {
      return readyResult('dc', '可去 · 跨服', total,
        `同大区跨服可达：访问 ${h.world} 排队约 ${fmtDur(h.visitQueue)}，加上传送与赶路合计约 ${fmtDur(total)}。最后确认在 ${fmtAge(age)}。${pulledTail(h)}`);
    }
    return waitResult(total, '情报过期',
      `最后确认在 ${fmtAge(age)}，超过跨服的 75 秒新鲜度阈值。先刷新确认，再决定是否访问 ${h.world}。`);
  }

  // Cross-DC hunt: never counted as reachable unless the user explicitly allows it.
  if (!ui.where.crossDc) {
    return {
      mode: 'blocked', group: 'blocked', label: '去不了', etaText: '跨区未开', etaSec: null,
      reason: '跨大区远行在出发条件中处于关闭状态。开启后，这只 S 级才会按跨区路线重新判定。',
      blockKind: 'cross-off'
    };
  }
  if (h.visitQueue > 120) {
    return waitResult(total, '排队偏长',
      `跨大区远行已开启，但访问 ${h.world} 的排队约 ${fmtDur(h.visitQueue)}，超出稳妥范围。先确认再动身。`);
  }
  if (age <= 60) {
    return readyResult('xdc', '可去 · 跨区', total,
      `跨大区远行已开启：转区入场约 3 分钟，加访问 ${h.world} 与传送，参考总耗时约 ${fmtDur(total)}。最后确认在 ${fmtAge(age)}。${pulledTail(h)}`);
  }
  return waitResult(total, '情报过期',
    `最后确认在 ${fmtAge(age)}，超过跨区的 60 秒新鲜度阈值。跨区成本更高，先刷新确认再出发。`);
}

function summarize(hunts) {
  const groups = { ready: 0, wait: 0, blocked: 0, inactive: 0 };
  const modes = { same: 0, dc: 0, xdc: 0, wait: 0, blocked: 0, inactive: 0 };
  for (const h of hunts) {
    const r = reachOf(h);
    groups[r.group] += 1;
    modes[r.mode] += 1;
  }
  return { groups, modes };
}

function buildView() {
  const base = activeHunts();
  const q = normQuery(ui.query);
  const searched = q ? base.filter(h => searchHaystack(h).includes(q)) : base.slice();
  const rr = new Map();
  const counts = { all: searched.length, ready: 0, wait: 0, blocked: 0, inactive: 0 };
  for (const h of searched) {
    const r = reachOf(h);
    rr.set(h.id, r);
    counts[r.group] += 1;
  }
  return { base, searched, rr, counts };
}

/* --- sort --------------------------------------------------------- */
function sortHunts(list, mode = ui.sort, rr = null) {
  const arr = list.slice();
  const expIndex = (h) => EXPANSIONS.indexOf(h.exp);
  const secondary = (a, b) => (a.baseOrder || 0) - (b.baseOrder || 0);
  const pinnedTier = (h) => (h.pinned ? 0 : 1);

  if (mode === 'manual') {
    const index = (h) => {
      const i = ui.manualOrder.indexOf(h.id);
      return i < 0 ? Number.MAX_SAFE_INTEGER : i;
    };
    arr.sort((a, b) => index(a) - index(b) || secondary(a, b));
    return arr;
  }

  arr.sort((a, b) => {
    const p = pinnedTier(a) - pinnedTier(b);
    if (p !== 0) return p;
    if (mode === 'fresh') return ageOf(a) - ageOf(b) || secondary(a, b);
    if (mode === 'found') return a.foundAgo - b.foundAgo || secondary(a, b);
    if (mode === 'zone') {
      return expIndex(a) - expIndex(b) ||
        a.zone.localeCompare(b.zone, 'zh-CN') ||
        a.world.localeCompare(b.world, 'zh-CN') ||
        secondary(a, b);
    }
    // reach-first: use the engine result captured for this render if possible
    const ra = rr ? rr.get(a.id) : reachOf(a);
    const rb = rr ? rr.get(b.id) : reachOf(b);
    return (GROUP_ORDER[ra.group] - GROUP_ORDER[rb.group]) ||
      (MODE_ORDER[ra.mode] - MODE_ORDER[rb.mode]) ||
      secondary(a, b);
  });
  return arr;
}

function ensureManualOrder() {
  const ids = ui.data.filter(h => !ui.removed.has(h.id)).map(h => h.id);
  const kept = ui.manualOrder.filter(id => ids.includes(id));
  const missing = ids.filter(id => !kept.includes(id));
  ui.manualOrder = kept.concat(missing);
}

/* --- route builder ------------------------------------------------ */
function buildRoute(h, r) {
  const ref = referenceEta(h);
  const sameWorld = h.world === CURRENT.world;
  const sameDc = h.dc === CURRENT.dc;
  const tele = Math.max(8, Math.round(h.travelSec * 0.48));
  const ride = Math.max(4, h.travelSec - tele);

  if (ui.where.inDuty) {
    return {
      total: null,
      steps: [
        { title: '先离开副本', sub: '副本内无法使用传送或跨服服务。退出后，可去状态会自动重算。', t: null },
        { title: `再前往 ${h.zone}`, sub: `参考路线约 ${fmtDur(ref)}。离开副本之前，不计入可去。`, t: null }
      ],
      footNote: '当前在副本中，不计入可去。'
    };
  }

  const steps = [];
  if (sameWorld) {
    steps.push({ title: `传送 · ${h.zone}`, sub: `最近以太之晶：${h.aetheryte}`, t: tele });
    steps.push({ title: `从 ${h.aetheryte} 出发`, sub: '骑乘 / 飞行到标记点，留意地图高低差。', t: ride });
  } else {
    if (!sameDc) {
      steps.push({ title: `跨大区远行 · ${h.dc}`, sub: `从主城大水晶旁的跨区入口出发。固定预留约 ${fmtDur(CROSS_DC_SEC)}。`, t: CROSS_DC_SEC });
    }
    steps.push({ title: `访问 ${h.world}`, sub: h.visitQueue === 0 ? '同服跨区无需排队。' : `同区跨服排队估算约 ${fmtDur(h.visitQueue)}。`, t: h.visitQueue });
    steps.push({ title: `传送 · ${h.zone}`, sub: `最近以太之晶：${h.aetheryte}`, t: tele });
    steps.push({ title: `从 ${h.aetheryte} 出发`, sub: '进入地图后前往标记点，注意地图分层。', t: ride });
  }
  steps.push({
    title: `到达 X:${h.x.toFixed(1)} Y:${h.y.toFixed(1)}`,
    sub: `${h.hp < 100 ? `目标已开怪，${h.hp}% HP` : '目标满血'} · 约 ${h.players} 人在场`,
    t: null
  });

  let footNote = '';
  if (r.group === 'wait') {
    footNote = h.visitQueue > 120
      ? '排队时长已计入，但超过稳妥范围，所以当前只算待确认。'
      : '路线本身可用；但情报过期，先刷新确认再出发。';
  } else if (r.group === 'blocked') {
    if (r.blockKind === 'cross-off') footNote = '跨区远行当前关闭，以下仅作路线参考，不计入可去。';
  }

  return { total: ref, steps, footNote };
}
