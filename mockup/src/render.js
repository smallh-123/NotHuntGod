'use strict';

/* ------------------------------------------------------------------
   我不是猎神 mockup · rendering
------------------------------------------------------------------- */

const $id = (id) => document.getElementById(id);
const els = {
  app: $id('app'),
  scroll: $id('scrollArea'),
  drawer: $id('drawer'),
  scrim: $id('scrim'),
  toastStack: $id('toastStack'),
  settingsLayer: $id('settingsLayer'),
  settingsNav: $id('settingsNav'),
  settingsBody: $id('settingsBody'),
  settingsTitle: $id('settingsTitle'),
  rankTabs: $id('rankTabs'),
  reachFilters: $id('reachFilters'),
  heroEyebrow: $id('heroEyebrow'),
  readyCount: $id('readyCount'),
  readyUnit: $id('readyUnit'),
  heroSub: $id('heroSub'),
  searchInput: $id('searchInput'),
  searchClear: $id('searchClear'),
  sortSel: $id('sortSel'),
  viewToggle: $id('viewToggle'),
  sizeSwitch: $id('sizeSwitch'),
  wherePill: $id('wherePill'),
  whereLabel: $id('whereLabel'),
  wherePop: $id('wherePop'),
  legendBtn: $id('legendBtn'),
  legendPop: $id('legendPop'),
  syncLabel: $id('syncLabel'),
  tabCountS: $id('tabCountS')
};

const PIN_SVG = '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M9.6 1.8 14.2 6.4l-1.5 1.5-.9-.3-2.7 2.7.2 2.3-1.3 1.3-2.4-2.4L3 14l-1-1 2.5-2.6-2.4-2.4L3.4 6.7l2.3.2 2.7-2.7-.3-.9Z" fill="currentColor"/></svg>';
const COMPASS_SVG = '<svg viewBox="0 0 32 32" aria-hidden="true"><circle cx="16" cy="16" r="12.4" fill="none" stroke="currentColor" stroke-width="1.2"/><path d="m20.8 11.2-2.9 6.7-6.7 2.9 2.9-6.7Z" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linejoin="round"/><circle cx="16" cy="16" r="1.5" fill="currentColor"/></svg>';
const FLAG_SVG = '<svg viewBox="0 0 18 18" aria-hidden="true"><path d="M4.2 15.5V3.2M4.6 3.6c2.5-1.1 4.6 1.4 7.2.3l1.6 5.2c-2.6 1.1-4.7-1.4-7.2-.3" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"/><circle cx="4.2" cy="15.3" r="1.1" fill="currentColor"/></svg>';
const CHAT_SVG = '<svg viewBox="0 0 18 18" aria-hidden="true"><path d="M3.2 3.7h11.6v8.6H8.4l-3.6 2.6v-2.6H3.2Z" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linejoin="round"/><path d="M6 7.2h6M6 9.5h4" stroke="currentColor" stroke-width="1.2" stroke-linecap="round"/></svg>';

function artVars(h, reachMode) {
  return `--a1:${h.a1};--a2:${h.a2};--reach:${REACH_COLOR[reachMode]}`;
}
function artImage(artId) {
  return `<img class="monster-photo" src="${PHOTO[artId] || ''}" alt="" draggable="false">`;
}

/* --- main desktop rendering -------------------------------------- */
function tileMarkup(h, r) {
  const age = ageOf(h);
  const pulled = h.hp < 100;
  const hpText = pulled ? `已开怪 ${h.hp}% HP` : '100% HP';
  if (r.group === 'inactive') {
    const inactiveTitle = `${h.name} · ${h.zone} · 暂无情报 — ${r.reason}`;
    const inactiveAria = `${h.name}，暂无情报，${h.zone}，${EXPANSION_NAME[h.exp] || h.exp}，点击查看全量图鉴卡片`;
    const inactiveCls = ['tile', h.id === ui.selectedId ? 'selected' : ''].filter(Boolean).join(' ');
    return `<button type="button" class="${inactiveCls}" data-id="${h.id}" data-reach="${r.mode}" data-group="${r.group}" draggable="true" title="${esc(inactiveTitle)}" aria-label="${esc(inactiveAria)}">` +
      `<div class="art" style="${artVars(h, r.mode)}">${artImage(h.art)}<span class="rank">${h.rank}</span></div>` +
      `<div class="state-row"><span class="state"><i aria-hidden="true"></i>${esc(r.label)}</span><span class="eta">${esc(r.etaText)}</span></div>` +
      `<div class="tile-name">${esc(h.name)}</div>` +
      `<div class="tile-place"><span>${esc(h.zone)}</span><span class="dotsep">·</span><span class="world">${esc(EXPANSION_NAME[h.exp] || h.exp)}</span></div>` +
      `<div class="tile-meta"><span>未收到存活报告</span></div>` +
      '</button>';
  }
  const mark = h.pinned
    ? `<span class="pin-mark" title="已置顶">${PIN_SVG}</span>`
    : (h.isNew ? '<span class="new-mark">NEW</span>' : '');
  const cls = ['tile', h.id === ui.selectedId ? 'selected' : '', h.muted ? 'is-muted' : '', h.isNew ? 'is-new' : ''].filter(Boolean).join(' ');
  const title = `${h.name} · ${h.zone} · ${r.label} — ${r.reason}`;
  const aria = `${h.name}，${r.label}，${h.zone}，${h.world}，${fmtAge(age)}，${hpText}`;
  return `<button type="button" class="${cls}" data-id="${h.id}" data-reach="${r.mode}" data-group="${r.group}" draggable="true" title="${esc(title)}" aria-label="${esc(aria)}">` +
    `<div class="art" style="${artVars(h, r.mode)}">${artImage(h.art)}${mark}<span class="rank">${h.rank}</span></div>` +
    `<div class="state-row"><span class="state"><i aria-hidden="true"></i>${esc(r.label)}</span><span class="eta">${esc(r.etaText)}</span></div>` +
    `<div class="tile-name">${esc(h.name)}</div>` +
    `<div class="tile-place"><span>${esc(h.zone)}</span><span class="dotsep">·</span><span class="world">${esc(h.world)}</span></div>` +
    `<div class="tile-meta"><span class="js-age" data-id="${h.id}">${fmtAge(age)}</span><span class="sep">·</span><span class="${pulled ? 'hp-pulled' : 'hp-healthy'}">${hpText}</span>${h.muted ? '<span class="sep">·</span><span class="muted-tag">已静音</span>' : ''}</div>` +
    '</button>';
}

function groupMarkup(key, list, vm) {
  const modes = { same: 0, dc: 0, xdc: 0, wait: 0, blocked: 0, inactive: 0 };
  for (const h of list) modes[vm.rr.get(h.id).mode] += 1;
  const collapsibleKey = (key === 'blocked' || key === 'inactive') ? key : null;
  const canCollapse = !!collapsibleKey && ui.filter !== key && !ui.query.trim();
  const collapsed = canCollapse && !!ui.collapsed[key];
  const title = key === 'ready' ? '现在可以出发' : key === 'wait' ? '先确认一下' : key === 'inactive' ? '本轮暂无情报' : '当前去不了';
  let sub = '';
  if (key === 'ready') {
    sub = `同服 ${modes.same} · 跨服 ${modes.dc}${modes.xdc ? ` · 跨区 ${modes.xdc}` : ''} · 双击可标点`;
  } else if (key === 'wait') {
    sub = [...new Set(list.map(h => vm.rr.get(h.id).etaText))].join(' / ') || '先确认，别白跑';
  } else if (key === 'inactive') {
    sub = collapsed ? '本轮还没有收到存活目击 · 展开查看' : '未收到存活报告 · 不计入可去 · 出现后立即重算';
  } else {
    const reasons = [...new Set(list.map(h => vm.rr.get(h.id).etaText))];
    sub = collapsed ? `${reasons.join(' / ')} · 未计入可去` : '未计入可去 · 路线仅作参考';
  }
  const toggle = canCollapse
    ? `<button class="group-toggle" type="button" data-toggle-group="${collapsibleKey}" aria-expanded="${!collapsed}">${collapsed ? '展开' : '收起'} <span aria-hidden="true">${collapsed ? '▾' : '▴'}</span></button>`
    : '';
  const tiles = sortHunts(list, ui.sort, vm.rr).map(h => tileMarkup(h, vm.rr.get(h.id))).join('');
  return `<section class="group${collapsed ? ' collapsed' : ''}" data-group="${key}">` +
    `<div class="group-head"><h2 class="group-title"><i class="g-dot" aria-hidden="true"></i>${title}<span class="g-count">${list.length}</span></h2>` +
    `<div class="group-sub"><span>${esc(sub)}</span>${toggle}</div></div>` +
    `<div class="grid">${tiles}</div></section>`;
}

function emptyStateHTML(title, desc, actionLabel, action) {
  return `<div class="empty-state"><div class="empty-art">${COMPASS_SVG}</div><h3>${esc(title)}</h3><p>${esc(desc)}</p>` +
    (actionLabel ? `<button class="btn btn-primary" type="button" data-empty-action="${action}">${esc(actionLabel)}</button>` : '') +
    '</div>';
}

function renderGroups(vm) {
  if (ui.tab !== 'S') {
    const tabName = ui.tab === 'FATE' ? '危命' : `${ui.tab} 级`;
    els.scroll.innerHTML = emptyStateHTML(
      `${tabName} · 同一张狩猎桌面`,
      '47 只 S 级全量图鉴已载入；A / B / 危命沿用同一套大图标、可去判定和筛选；各自的接收范围、聊天与声音开关已经放进设置里。',
      '回到 S 级', 'back-s'
    );
    return;
  }

  const filtered = ui.filter === 'all' ? vm.searched : vm.searched.filter(h => vm.rr.get(h.id).group === ui.filter);
  if (!vm.base.length) {
    els.scroll.innerHTML = emptyStateHTML('列表被清空了', '所有 S 级都被你从列表移除了。重新同步会恢复演示数据，并重置计时。', '重新同步', 'refresh');
    return;
  }
  if (!vm.searched.length) {
    els.scroll.innerHTML = emptyStateHTML(`找不到“${ui.query.trim()}”`, '试试怪物名、地图、服务器，或只输入名字的一部分。也可以清空搜索，回到整张桌面。', '清除搜索', 'clear-search');
    return;
  }
  if (!filtered.length) {
    if (ui.filter === 'ready' && ui.where.inDuty) {
      els.scroll.innerHTML = emptyStateHTML('现在在副本里，出发全部暂停', '所有“可去”路线都被副本状态挡住了。离开副本后，可去分组会自动恢复。', '退出副本（演示）', 'leave-duty');
    } else if (ui.filter === 'ready') {
      els.scroll.innerHTML = emptyStateHTML('现在没有可去的 S 级', '剩下的存活情报要么过期待确认，要么有已知阻挡。打开“全部”看看它们卡在哪里。', '查看全部', 'all');
    } else if (ui.filter === 'wait') {
      els.scroll.innerHTML = emptyStateHTML('现在没有待确认的 S 级', '每一只存活 S 级都有明确结论：现在可去，或已知去不了。', '查看全部', 'all');
    } else if (ui.filter === 'blocked') {
      els.scroll.innerHTML = emptyStateHTML('没有去不了的 S 级', '当前没有已知阻挡。所有显示出来的存活 S 级都满足可去条件。', '查看全部', 'all');
    } else if (ui.filter === 'inactive') {
      els.scroll.innerHTML = emptyStateHTML('没有暂无情报的 S 级', '全量图鉴里的每一只 S 级都已经收到存活报告。', '查看全部', 'all');
    } else {
      els.scroll.innerHTML = emptyStateHTML(`“${ui.query.trim()}”不在当前分组`, '搜索只在当前可去状态里查找。它可能在其他分组，试试“全部”。', '查看全部结果', 'all');
    }
    return;
  }

  let html = '';
  if (ui.where.inDuty) {
    html += '<div class="duty-banner"><span class="duty-ico" aria-hidden="true"><i></i></span><span><b>你正在副本中</b> · 所有出发路线已暂停，离开副本后会自动恢复。</span><button class="btn btn-small" type="button" data-empty-action="leave-duty">退出副本（演示）</button></div>';
  }
  for (const key of STATE_ORDER) {
    const list = filtered.filter(h => vm.rr.get(h.id).group === key);
    if (!list.length) continue;
    html += groupMarkup(key, list, vm);
  }
  els.scroll.innerHTML = html;
  bindTileDrag();
}

function renderFilters(vm) {
  if (ui.tab !== 'S') {
    els.reachFilters.innerHTML = '<span class="filters-note">A / B / 危命沿用同一套可去分组与筛选</span>';
    return;
  }
  const defs = [
    ['all', '全部', null],
    ['ready', '可去', 'ready'],
    ['wait', '待确认', 'wait'],
    ['blocked', '去不了', 'blocked'],
    ['inactive', '暂无情报', 'inactive']
  ];
  els.reachFilters.innerHTML = defs.map(([key, label, dot]) => {
    const active = ui.filter === key;
    return `<button type="button" class="filter-chip${active ? ' active' : ''}" data-filter="${key}" aria-pressed="${active}">${dot ? `<i class="chip-dot" aria-hidden="true"></i>` : ''}${label} <b>${vm.counts[key]}</b></button>`;
  }).join('');
}

function renderTabs() {
  $$('.tab', els.rankTabs).forEach(b => b.classList.toggle('active', b.dataset.tab === ui.tab));
  els.tabCountS.textContent = String(ui.data.filter(h => !ui.removed.has(h.id)).length);
}

function renderHero() {
  if (ui.tab !== 'S') {
    const tabName = ui.tab === 'FATE' ? '危命' : `${ui.tab} 级`;
    els.heroEyebrow.textContent = `${tabName} · 同一张狩猎桌面`;
    els.readyCount.textContent = '—';
    els.readyUnit.textContent = `${tabName}还没装样本`;
    els.readyUnit.classList.add('long');
    els.heroSub.innerHTML = '<span class="seg-note">S 级全量图鉴 47 只已载入；A / B / 危命沿用同一张图标桌面、可去判定与设置。</span>';
    return;
  }
  els.readyUnit.classList.remove('long');
  els.readyUnit.textContent = '只现在可去';
  const hunts = ui.data.filter(h => !ui.removed.has(h.id));
  const s = summarize(hunts);
  els.readyCount.textContent = String(s.groups.ready);
  if (ui.where.inDuty) {
    els.heroEyebrow.textContent = 'S 级 · 出发已暂停';
    els.heroSub.innerHTML = '<span class="seg wait"><i aria-hidden="true"></i>当前在副本中，全部出发暂停</span><span class="seg-note">退出副本后自动恢复</span>';
    return;
  }
  els.heroEyebrow.textContent = `S 级 · 实时狩猎桌面 · 全量 ${hunts.length} 只`;
  const segs = [
    `<span class="seg same"><i aria-hidden="true"></i>同服直达 <b>${s.modes.same}</b></span>`,
    `<span class="seg near"><i aria-hidden="true"></i>跨服可达 <b>${s.modes.dc}</b></span>`
  ];
  if (s.modes.xdc > 0) segs.push(`<span class="seg cross"><i aria-hidden="true"></i>跨区可达 <b>${s.modes.xdc}</b></span>`);
  segs.push(`<span class="seg wait"><i aria-hidden="true"></i>待确认 <b>${s.groups.wait}</b></span>`);
  segs.push(`<span class="seg blocked"><i aria-hidden="true"></i>去不了 <b>${s.groups.blocked}</b></span>`);
  if (s.groups.inactive > 0) segs.push(`<span class="seg inactive"><i aria-hidden="true"></i>暂无情报 <b>${s.groups.inactive}</b></span>`);
  els.heroSub.innerHTML = segs.join('');
}

function syncStaticControls() {
  $$('.tab', els.rankTabs).forEach(b => b.classList.toggle('active', b.dataset.tab === ui.tab));
  if (els.sortSel.value !== ui.sort) els.sortSel.value = ui.sort;
  els.app.dataset.view = ui.view;
  $$('#viewToggle [data-view]').forEach(b => b.classList.toggle('active', b.dataset.view === ui.view));
  els.app.dataset.density = ui.density;
  $$('#sizeSwitch [data-size]').forEach(b => b.classList.toggle('active', b.dataset.size === ui.density));
  $$('[data-set-density]').forEach(b => b.classList.toggle('on', b.dataset.setDensity === ui.density));
  const query = ui.query;
  if (els.searchInput.value !== query) els.searchInput.value = query;
  els.searchClear.hidden = !query;
  els.wherePill.classList.toggle('duty', ui.where.inDuty);
  els.whereLabel.textContent = ui.where.inDuty ? `${CURRENT.world} · 副本中` : `${CURRENT.world} · ${CURRENT.dc}`;
  syncWhereInputs();
  renderTabs();
}

function syncWhereInputs() {
  $$('[data-toggle]').forEach(input => {
    const key = input.dataset.toggle;
    if (key in ui.where) input.checked = ui.where[key];
  });
}

function rememberRenderedModes() {
  const modes = new Map();
  for (const h of ui.data) {
    if (!ui.removed.has(h.id)) modes.set(h.id, reachOf(h).mode);
  }
  ui.lastModes = modes;
}

function refreshList() {
  const vm = buildView();
  renderGroups(vm);
  renderFilters(vm);
  syncStaticControls();
  rememberRenderedModes();
}

function renderAll() {
  const vm = buildView();
  renderTabs();
  renderHero();
  renderGroups(vm);
  renderFilters(vm);
  syncStaticControls();
  rememberRenderedModes();
}

/* --- detail drawer ----------------------------------------------- */
function mapSvg(h) {
  const seed = [...h.id].reduce((a, ch) => a + ch.charCodeAt(0), 0);
  const dots = Array.from({ length: 16 }, (_, i) => {
    const x = 20 + ((seed * (i + 3) * 17) % 380);
    const y = 18 + ((seed * (i + 5) * 11) % 124);
    return `<circle cx="${x}" cy="${y}" r="${i % 4 === 0 ? 1.5 : 1}"/>`;
  }).join('');
  return `<svg viewBox="0 0 420 160" preserveAspectRatio="none" aria-hidden="true">` +
    '<defs><pattern id="mapGrid" width="24" height="24" patternUnits="userSpaceOnUse"><path d="M24 0H0V24" fill="none" stroke="rgba(134,162,189,.09)" stroke-width="1"/></pattern></defs>' +
    '<rect width="420" height="160" fill="#0b1219"/><rect width="420" height="160" fill="url(#mapGrid)"/>' +
    '<g fill="none" stroke="rgba(139,172,201,.16)" stroke-width="1.1">' +
    '<path d="M-20 36C56 73 122 33 188 58S327 79 440 42"/><path d="M-18 130C67 92 118 120 190 102S310 130 438 108"/>' +
    '<path d="M98 -15C109 42 82 80 100 174"/><path d="M312 -15C303 46 329 94 305 174"/></g>' +
    '<path d="M25 105C50 57 104 39 148 62 176 25 241 27 268 70 316 46 367 67 388 108 333 142 259 137 211 147 138 157 51 139 25 105Z" fill="rgba(109,145,175,.075)" stroke="rgba(145,180,209,.28)" stroke-width="1.1"/>' +
    '<path d="M50 100Q117 57 186 90T357 89" fill="none" stroke="rgba(231,194,132,.3)" stroke-width="1.2" stroke-dasharray="4 4"/>' +
    '<path d="M62 94 84 76 104 88 128 70 153 83" fill="none" stroke="rgba(197,214,229,.22)" stroke-width="1"/>' +
    `<g fill="rgba(211,225,238,.48)">${dots}</g>` +
    '<g fill="none" stroke="rgba(229,191,127,.35)" stroke-width="1"><path d="M371 28h18M380 19v18"/></g>' +
    '</svg>';
}
function mapX(h) { return 25 + Math.min(1, Math.max(0, (h.x - 8) / 32)) * 55; }
function mapY(h) { return 24 + Math.min(1, Math.max(0, (h.y - 5) / 34)) * 52; }

function primaryAction(h, r) {
  if (r.group === 'inactive') return { action: 'activate-hunt', label: '模拟收到上报' };
  if (r.group === 'ready') {
    return { action: 'go', label: r.mode === 'same' ? '前往并传送' : r.mode === 'dc' ? '跨服前往' : '跨区前往' };
  }
  if (r.group === 'wait') return { action: 'refresh-one', label: '刷新确认' };
  if (r.etaText === '副本中') return { action: 'leave-duty', label: '退出副本（演示）' };
  return { action: 'enable-cross', label: '开启跨区远行' };
}

function renderDetail(id, keepScroll = false) {
  const h = getHunt(id);
  if (!h) return;
  const r = reachOf(h);
  const prevScrollInactive = keepScroll ? (els.drawer.querySelector('.drawer-scroll')?.scrollTop || 0) : 0;
  if (r.group === 'inactive') {
    const kicker = `${h.rank} 级恶名精英 · ${EXPANSION_NAME[h.exp] || ''}`;
    const enLine = h.en ? `${h.en} · S-RANK MARK` : 'S-RANK MARK';
    const totalCount = ui.data.filter(x => !ui.removed.has(x.id)).length;
    const liveCount = ui.data.filter(x => !ui.removed.has(x.id) && x.active !== false).length;
    const pinTitle = h.pinned ? '取消置顶' : '置顶这只';
    const pinActive = h.pinned ? ' is-on' : '';
    els.drawer.setAttribute('aria-label', `${h.name} 的图鉴卡片`);
    els.drawer.innerHTML = `<div class="drawer-scroll">` +
      `<div class="d-top"><span class="d-kicker">${esc(kicker)}</span><button class="icon-btn d-close" type="button" data-action="close" aria-label="关闭详情"><svg viewBox="0 0 18 18" aria-hidden="true"><path d="m4 4 10 10M14 4 4 14" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/></svg></button></div>` +
      `<div class="d-hero"><div class="art" style="${artVars(h, r.mode)}">${artImage(h.art)}<span class="rank">${h.rank}</span></div>` +
      `<div class="d-title"><h2>${esc(h.name)}</h2><p class="d-en">${esc(enLine)}</p><div class="d-zone"><span>${esc(h.zone)}</span><span class="sep">·</span><span>${esc(EXPANSION_NAME[h.exp] || '')}</span></div></div></div>` +
      `<div class="reach-box" data-reach="inactive"><div class="reach-line"><span class="reach-label"><i aria-hidden="true"></i>${esc(r.label)}</span><span class="reach-eta">${esc(r.etaText)}</span></div><p>${esc(r.reason)}</p>` +
      `<div class="reach-facts"><span>全量 <b>${totalCount} 只</b> S 级之一</span><span>当前有 <b>${liveCount} 只</b>带存活情报</span><span>不计入可去</span></div></div>` +
      `<div class="action-main"><button class="btn btn-primary" type="button" data-action="activate-hunt">模拟收到上报 <span aria-hidden="true">→</span></button>` +
      `<button class="icon-btn pin-btn${pinActive}" type="button" data-action="pin" title="${pinTitle}" aria-label="${pinTitle}">${PIN_SVG}</button></div>` +
      '<div class="d-section"><h3 class="d-section-title">图鉴资料</h3><div class="facts-grid">' +
      `<div class="fact"><small>资料片</small><b>${esc(EXPANSION_NAME[h.exp] || h.exp)}</b></div>` +
      `<div class="fact"><small>地图</small><b>${esc(h.zone)}</b></div>` +
      '<div class="fact"><small>当前状态</small><b>暂无情报</b></div>' +
      '<div class="fact"><small>收到存活上报后</small><b>立刻按可去规则重算</b></div>' +
      '</div></div>' +
      '<div class="d-section"><h3 class="d-section-title">为什么在这里</h3>' +
      '<p class="d-note">我不是猎神 始终保留全部 47 只 S 级的图鉴位置。没有存活目击的 S 级显示为“暂无情报”，不占用“现在可去”的计数，也不会估算 ETA、编造路线。' +
      '<br><br>点上面的“模拟收到上报”，会像中继刚收到一次目击一样，把这只怪按当前服务器、排队与新鲜度条件重新判定。</p></div>' +
      '</div>';
    if (keepScroll) {
      const ns = els.drawer.querySelector('.drawer-scroll');
      if (ns) ns.scrollTop = prevScrollInactive;
    }
    return;
  }
  const age = ageOf(h);
  const route = buildRoute(h, r);
  const prevScroll = keepScroll ? (els.drawer.querySelector('.drawer-scroll')?.scrollTop || 0) : 0;
  const primary = primaryAction(h, r);
  const pulled = h.hp < 100;
  const threshold = r.mode === 'same' ? '90 秒' : r.mode === 'dc' ? '75 秒' : r.mode === 'xdc' ? '60 秒' : '—';
  const etaText = r.group === 'ready' ? `≈ ${fmtClock(r.etaSec)}` : (r.etaSec != null ? `参考 ${fmtClock(r.etaSec)}` : '未计入');
  const px = mapX(h), py = mapY(h);
  const stepsHtml = route.steps.map((step, i) =>
    `<div class="route-step"><span class="route-num">${i + 1}</span><div class="route-body"><b>${esc(step.title)}</b><small>${esc(step.sub)}</small>` +
    (step.t != null ? `<div class="route-meta">${step.t === 0 ? '即时' : `约 ${fmtDur(step.t)}`}</div>` : '') +
    '</div></div>'
  ).join('');
  const totalLabel = route.total == null ? '' : `<span>${r.group === 'ready' ? '预计' : '参考'} <b>≈ ${fmtClock(route.total)}</b></span>`;
  const kicker = `${h.rank} 级恶名精英 · ${EXPANSION_NAME[h.exp] || ''}`;
  const enLine = h.en ? `${h.en} · S-RANK MARK` : 'S-RANK MARK';
  const pinTitle = h.pinned ? '取消置顶' : '置顶这只';
  const muteLabel = h.muted ? '取消静音' : '静音这只';
  const pinActive = h.pinned ? ' is-on' : '';

  els.drawer.setAttribute('aria-label', `${h.name} 的详情`);
  els.drawer.innerHTML = `<div class="drawer-scroll">` +
    `<div class="d-top"><span class="d-kicker">${esc(kicker)}</span><button class="icon-btn d-close" type="button" data-action="close" aria-label="关闭详情"><svg viewBox="0 0 18 18" aria-hidden="true"><path d="m4 4 10 10M14 4 4 14" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/></svg></button></div>` +
    `<div class="d-hero"><div class="art" style="${artVars(h, r.mode)}">${artImage(h.art)}<span class="rank">${h.rank}</span></div>` +
    `<div class="d-title"><h2>${esc(h.name)}</h2><p class="d-en">${esc(enLine)}</p><div class="d-zone"><span>${esc(h.zone)}</span><span class="sep">·</span><span>${esc(h.world)}</span><span class="sep">·</span><span>${esc(h.dc)}</span></div></div></div>` +
    `<div class="reach-box" data-reach="${r.mode}"><div class="reach-line"><span class="reach-label"><i aria-hidden="true"></i>${esc(r.label)}</span><span class="reach-eta">${esc(etaText)}</span></div><p>${esc(r.reason)}</p>` +
    `<div class="reach-facts"><span class="js-age" data-id="${h.id}">${fmtAge(age)}</span><span><b>${h.confirmers} 人</b> 证实</span><span>新鲜度阈值 <b>${threshold}</b></span></div></div>` +
    // Primary actions stay above the fold: an urgent S-rank should not require scrolling first.
    `<div class="action-main"><button class="btn btn-primary" type="button" data-action="${primary.action}">${esc(primary.label)} <span aria-hidden="true">→</span></button>` +
    `<button class="icon-btn" type="button" data-action="flag" title="地图标点" aria-label="地图标点">${FLAG_SVG}</button>` +
    `<button class="icon-btn" type="button" data-action="chat" title="发到聊天" aria-label="发到聊天">${CHAT_SVG}</button>` +
    `<button class="icon-btn pin-btn${pinActive}" type="button" data-action="pin" title="${pinTitle}" aria-label="${pinTitle}">${PIN_SVG}</button></div>` +
    '<div class="d-section"><h3 class="d-section-title">情报</h3><div class="facts-grid">' +
    `<div class="fact"><small>状态</small><b>${pulled ? `<em>已开怪 · ${h.hp}% HP</em>` : '健康 · 100% HP'}</b></div>` +
    `<div class="fact"><small>在场玩家</small><b>约 ${h.players} 人</b></div>` +
    `<div class="fact"><small>上次目击</small><b>${esc(fmtAgo(h.foundAgo))}</b></div>` +
    `<div class="fact"><small>上次击杀</small><b>${esc(h.lastKill || '未知')}</b></div>` +
    '</div></div>' +
    '<div class="d-section"><h3 class="d-section-title">路线</h3><div class="route">' + stepsHtml + '</div>' +
    `<div class="route-foot"><span>${esc(route.footNote || '到达后请按队伍标点集合。')}</span>${totalLabel}</div></div>` +
    '<div class="d-section"><h3 class="d-section-title">位置</h3>' +
    `<div class="minimap" style="--px:${px.toFixed(1)}%;--py:${py.toFixed(1)}%">${mapSvg(h)}<span class="map-pulse" aria-hidden="true"></span><span class="map-pin" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M12 2.8c-3.6 0-6.4 2.8-6.4 6.3 0 4.8 6.4 12.1 6.4 12.1s6.4-7.3 6.4-12.1c0-3.5-2.8-6.3-6.4-6.3Z" fill="currentColor"/><circle cx="12" cy="9" r="2.2" fill="#1a1712"/></svg></span>` +
    `<span class="map-label">X:${h.x.toFixed(1)} · Y:${h.y.toFixed(1)}</span><span class="map-note">点位示意</span></div>` +
    '<div class="map-actions"><button class="btn btn-small" type="button" data-action="copy">复制坐标</button></div></div>' +
    '<div class="d-section"><h3 class="d-section-title">更多</h3>' +
    `<div class="action-more"><button class="btn btn-small" type="button" data-action="flag">地图标点</button><button class="btn btn-small" type="button" data-action="chat">发到聊天</button>` +
    `<button class="btn btn-small" type="button" data-action="mute">${muteLabel}</button><button class="btn btn-small btn-danger" type="button" data-action="remove">从列表移除</button></div>` +
    '<p class="d-note"><strong>可去</strong>只说明按最后已知信息，路线可用、情报够新；它不是游戏官方承诺。出发按钮只执行你点击的那一次动作，不会后台换服或抢怪。</p></div>' +
    '</div>';
  if (keepScroll) {
    const ns = els.drawer.querySelector('.drawer-scroll');
    if (ns) ns.scrollTop = prevScroll;
  }
}

/* --- toasts ------------------------------------------------------ */
function removeToast(node) {
  if (!node || !node.isConnected) return;
  node.classList.add('leaving');
  setTimeout(() => node.remove(), 230);
}
function showToast(opts) {
  const { kicker = '', title = '', sub = '', art = null, artStyleInline = '', actions = [], timeout = 8000, mini = false } = opts;
  while (els.toastStack.children.length >= 4) els.toastStack.firstElementChild.remove();
  const node = document.createElement('div');
  node.className = 'toast' + (mini ? ' mini' : '');
  node.innerHTML =
    (art ? `<div class="art" style="${artStyleInline}">${artImage(art)}</div>` : '') +
    `<div class="toast-main">${kicker ? `<div class="toast-kicker">${esc(kicker)}</div>` : ''}` +
    `<div class="toast-title">${esc(title)}</div>${sub ? `<div class="toast-sub">${esc(sub)}</div>` : ''}` +
    (actions.length ? `<div class="toast-actions">${actions.map((a, i) => `<button type="button" class="text-btn" data-toast-action="${i}">${esc(a.label)} →</button>`).join('')}</div>` : '') +
    '</div><button type="button" class="toast-close" aria-label="关闭提醒">×</button>';
  node.querySelector('.toast-close').addEventListener('click', () => removeToast(node));
  node.querySelectorAll('[data-toast-action]').forEach(btn => {
    btn.addEventListener('click', () => {
      const a = actions[Number(btn.dataset.toastAction)];
      removeToast(node);
      if (a && typeof a.fn === 'function') a.fn();
    });
  });
  els.toastStack.appendChild(node);
  if (timeout > 0) setTimeout(() => removeToast(node), timeout);
  return node;
}
function showMiniToast(title, sub = '') {
  return showToast({ mini: true, title, sub, timeout: 3600 });
}

/* --- settings: static content templates -------------------------- */
const SETTINGS_TABS = [
  { id: 'general', icon: '▤', label: '简报与接收' },
  { id: 'notify', icon: '◉', label: '通知' },
  { id: 'look', icon: '▦', label: '外观与操作' },
  { id: 'relay', icon: '⇄', label: '中继' },
  { id: 'about', icon: '✦', label: '关于' }
];
const SETTINGS_TITLES = {
  general: '简报与接收', notify: '通知与声音', look: '外观与操作', relay: '中继与共享', about: '关于 我不是猎神'
};
const PREF_DEFAULTS = {
  chatS: true, chatA: false, chatB: false, chatFate: false,
  soundS: true, soundA: false, soundB: false, soundFate: false,
  onlyReadyS: true, mergeBursts: true, muteDuty: true,
  worldIcon: true, italic: false,
  reportS: true, reportA: false, reportB: false, reportFate: false,
  autoReconnect: true, shareHunts: true, shareFates: false, rememberFilter: true
};
const SCOPE_CHOICES = [['off', '关闭'], ['same', '同服'], ['dc', '同区'], ['xdc', '跨区'], ['all', '全部']];

function prefOn(key) {
  return ui.prefs[key] === undefined ? !!PREF_DEFAULTS[key] : !!ui.prefs[key];
}
function sw(key, label = '') {
  return `<input class="switch" type="checkbox" data-pref="${key}"${prefOn(key) ? ' checked' : ''} aria-label="${esc(label || key)}">`;
}
function whereSw(key, label) {
  return `<input class="switch" type="checkbox" data-toggle="${key}"${ui.where[key] ? ' checked' : ''} aria-label="${esc(label)}">`;
}
function matrixHTML() {
  const head = ['<div></div>'].concat(SCOPE_CHOICES.map(([, l]) => `<div class="matrix-head">${l}</div>`)).join('');
  const rows = ['S', 'A', 'B', 'FATE'].map(rank => {
    const label = rank === 'FATE' ? '危命' : `${rank} 级`;
    const cur = ui.receiveScope[rank];
    return `<div class="matrix-label">${label}</div>` + SCOPE_CHOICES.map(([val, text]) =>
      `<button type="button" class="m-opt${cur === val ? ' on' : ''}" data-scope="${rank}" data-scope-val="${val}" aria-pressed="${cur === val}">${text}</button>`
    ).join('');
  }).join('');
  return `<div class="matrix">${head}${rows}</div>`;
}

const SETTINGS_TEMPLATES = {
  general() {
    return `
      <p class="set-intro">先决定“为什么要提醒我”。默认只接 S 级与同大区情报，够用就不吵。</p>
      <div class="set-block">
        <h3>接收范围 <span class="settings-mini">按等级</span></h3>
        <p class="block-sub">“同区”= 同服 + 同大区跨服。这里决定中继向你推送什么；顶部“可去”筛选用的是出发条件，两者不混用。</p>
        ${matrixHTML()}
        <div class="set-inline-note">S 级默认“同区”；A / B / 危命默认关闭。可以逐只静音，不用把整类关掉。</div>
      </div>
      <div class="set-block">
        <h3>出发条件</h3>
        <div class="set-row"><div class="row-copy"><b>把跨大区远行算作可去</b><small>默认关闭。远行固定预留 ${fmtDur(CROSS_DC_SEC)}，不计入默认的“可去”。</small></div>${whereSw('crossDc', '把跨大区远行算作可去')}</div>
        <div class="set-row"><div class="row-copy"><b>演示：当前在副本中</b><small>打开后所有出发路线暂停、可去数归零，用来检查空状态。</small></div>${whereSw('inDuty', '演示：当前在副本中')}</div>
      </div>
      <div class="set-block">
        <h3>上报我的目击</h3>
        <p class="block-sub">关闭时插件仍能接收，但不会把你的游戏内目击发给中继。只分享怪物、位置、时间与状态等公开目击数据。</p>
        <div class="set-row"><div class="row-copy"><b>S 级目击</b><small>最主要的上报项；关闭后不会自动发现并上报 S 级。</small></div>${sw('reportS', '上报 S 级目击')}</div>
        <div class="set-row"><div class="row-copy"><b>A 级目击</b><small>默认关闭，避免小怪通知占满中继。</small></div>${sw('reportA', '上报 A 级目击')}</div>
        <div class="set-row"><div class="row-copy"><b>B 级目击</b><small>默认关闭。</small></div>${sw('reportB', '上报 B 级目击')}</div>
        <div class="set-row"><div class="row-copy"><b>危命目击</b><small>默认关闭；单独由下方“通知”里的危命开关控制提醒。</small></div>${sw('reportFate', '上报危命目击')}</div>
      </div>`;
  },

  notify() {
    return `
      <p class="set-intro">声音负责让你抬头，聊天负责留下坐标。分开设置，别让 A 级和危命把 S 级淹了。</p>
      <div class="set-block">
        <h3>S 级 <span class="settings-mini">最重要</span></h3>
        <div class="set-row"><div class="row-copy"><b>发送到聊天</b><small>一行紧凑情报：名称、地图、坐标、服务器与确认时间。</small></div>${sw('chatS', 'S 级发送到聊天')}</div>
        <div class="set-row"><div class="row-copy"><b>播放声音</b><small>声音文件：hunt_s.ogg。</small></div>${sw('soundS', 'S 级播放声音')}</div>
        <div class="set-row"><div class="row-copy"><b>只在可去时响</b><small>推荐开启；待确认或去不了的不打扰。</small></div>${sw('onlyReadyS', 'S 级只在可去时响')}</div>
      </div>
      <div class="set-block">
        <h3>其他等级与危命</h3>
        <div class="set-row"><div class="row-copy"><b>A 级 · 聊天 / 声音</b><small>默认只保留声音开关，聊天按钮在下面。</small></div>${sw('soundA', 'A 级播放声音')}</div>
        <div class="set-row"><div class="row-copy"><b>B 级 · 声音</b><small>默认关闭。</small></div>${sw('soundB', 'B 级播放声音')}</div>
        <div class="set-row"><div class="row-copy"><b>危命 · 聊天</b><small>可在“编辑危命选择”里逐条设为聊天或声音。</small></div>${sw('chatFate', '危命发送到聊天')}</div>
        <div class="set-row"><div class="row-copy"><b>危命 · 声音</b><small>默认关闭。</small></div>${sw('soundFate', '危命播放声音')}</div>
      </div>
      <div class="set-block">
        <h3>声音</h3>
        <div class="field-line"><label>声音文件</label><input type="text" value="hunt_s.ogg" spellcheck="false"></div>
        <div class="field-line"><label>音量</label><input type="range" min="0" max="100" value="55" data-range-output="volumeOut" aria-label="音量"><span class="range-val" id="volumeOut">55%</span></div>
        <div class="set-inline-note"><button class="text-btn" type="button" data-pref-action="test-sound">试听 →</button> 可换成自己的音频文件；按 S / A / B / 危命分别指定。</div>
      </div>
      <div class="set-block">
        <h3>聊天与少打扰</h3>
        <div class="field-line"><label>输出频道</label><select class="mini-select" data-pref-select="channel"><option>自定义 56（Sonar 原频道）</option><option>小队</option><option>部队</option><option>默语</option></select></div>
        <div class="set-row"><div class="row-copy"><b>跨世界图标</b><small>在名字前显示来源服务器。</small></div>${sw('worldIcon', '显示跨世界图标')}</div>
        <div class="set-row"><div class="row-copy"><b>斜体</b><small>让简报看起来像中继，而不是队友发言。</small></div>${sw('italic', '使用斜体')}</div>
        <div class="set-row"><div class="row-copy"><b>合并连发的提醒</b><small>10 秒内连续来的下一只合并成“又来了 2 只”，不叠满屏。</small></div>${sw('mergeBursts', '合并连发提醒')}</div>
        <div class="set-row"><div class="row-copy"><b>副本中静音</b><small>在副本里关闭聊天与声音，但不丢情报。</small></div>${sw('muteDuty', '副本中静音')}</div>
      </div>`;
  },

  look() {
    const sortOpts = [['reach', '可去优先'], ['fresh', '最新确认'], ['found', '最新发现'], ['zone', '地区与地图'], ['manual', '手动排序']]
      .map(([v, l]) => `<option value="${v}"${ui.sort === v ? ' selected' : ''}>${l}</option>`).join('');
    return `
      <p class="set-intro">这一页的改动会立刻作用到狩猎桌面。大图标是主角，其他元素都要给它让路。</p>
      <div class="set-block">
        <h3>图标密度</h3>
        <p class="block-sub">像调 Windows 桌面图标大小一样：先选一个你扫得动的尺寸，再看一屏能放几只。</p>
        <div class="pill-choice">
          <button type="button" data-set-density="s" class="${ui.density === 's' ? 'on' : ''}">小图标 S</button>
          <button type="button" data-set-density="m" class="${ui.density === 'm' ? 'on' : ''}">中图标 M</button>
          <button type="button" data-set-density="l" class="${ui.density === 'l' ? 'on' : ''}">大图标 L</button>
        </div>
        <div class="set-row"><div class="row-copy"><b>默认排序</b><small>只在打开、切换筛选或你改变排序时重排；默认不会每秒跳动。</small></div><select class="mini-select" data-set-sort aria-label="默认排序">${sortOpts}</select></div>
        <div class="set-row"><div class="row-copy"><b>默认视图</b><small>大图标桌面是主视图。需要连续扫很多条时可切列表。</small></div><span class="settings-value">大图标桌面</span></div>
      </div>
      <div class="set-block">
        <h3>点击与快捷动作</h3>
        <div class="set-row"><div class="row-copy"><b>双击卡片</b><small>原型中立即地图标点；设置里保持 Sonar 的单击行为。</small></div><select class="mini-select" data-pref-select="dblClick"><option>地图标点</option><option>发到聊天</option><option>传送</option><option>无</option></select></div>
        <div class="set-row"><div class="row-copy"><b>右键</b><small>与 Sonar 一样可改：右键 / 中键 + Ctrl / Shift / Alt 可分别绑定。</small></div><select class="mini-select" data-pref-select="rightClick"><option>地图标点</option><option>发到聊天</option><option>传送</option><option>无</option></select></div>
        <div class="set-row"><div class="row-copy"><b>中键</b><small>沿用 Sonar 默认值：发到聊天。</small></div><select class="mini-select" data-pref-select="middleClick"><option>发到聊天</option><option>地图标点</option><option>传送</option><option>无</option></select></div>
        <div class="set-row"><div class="row-copy"><b>Ctrl + 右键</b><small>沿用 Sonar 默认值：从列表移除。</small></div><select class="mini-select" data-pref-select="ctrlRightClick"><option>从列表移除</option><option>无</option></select></div>
      </div>
      <div class="set-block">
        <h3>窗口</h3>
        <div class="set-row"><div class="row-copy"><b>恢复上次筛选</b><small>记住“可去 / 待确认 / 去不了”的选择。</small></div>${sw('rememberFilter', '恢复上次筛选')}</div>
        <div class="set-row"><div class="row-copy"><b>窗口透明度 / 锁定</b><small>沿用 Sonar 的常规窗口选项；原型不模拟这些系统级行为。</small></div><span class="settings-value">75%</span></div>
      </div>`;
  },

  relay() {
    return `
      <p class="set-intro">界面只认一层薄薄的中继接口。接收、上报与重连在后台完成，不会卡住游戏内的每一帧。</p>
      <div class="connection-card">
        <span class="connection-orb" aria-hidden="true"><i></i></span>
        <div><b>NHG Relay v1 · 已连接</b><small>延迟 42 ms · 最近同步 ${timeOfDay(ui.lastSyncAt)} · 自动重连</small></div>
        <button class="btn btn-small" type="button" data-pref-action="reconnect">重新连接</button>
      </div>
      <div class="set-block">
        <h3>接入点</h3>
        <div class="field-line"><label>中继地址</label><input type="text" value="wss://relay.example/nhg" spellcheck="false"></div>
        <div class="field-line"><label>共享身份</label><input type="text" value="本角色 · 匿名哈希（不上传角色令牌）" spellcheck="false" readonly></div>
        <div class="set-inline-note">原型不会建立真实连接；所有“已连接”和延迟都只是演示值。真实实现中，地址和凭据属于中继设置，不写进界面代码。</div>
      </div>
      <div class="set-block">
        <h3>共享与重连</h3>
        <div class="set-row"><div class="row-copy"><b>自动重连</b><small>断线后退避重试；主窗右上角显示连接状态。</small></div>${sw('autoReconnect', '自动重连')}</div>
        <div class="set-row"><div class="row-copy"><b>共享狩猎目击</b><small>S / A / B 的目击数据；具体等级在上报设置里再细分。</small></div>${sw('shareHunts', '共享狩猎目击')}</div>
        <div class="set-row"><div class="row-copy"><b>共享危命目击</b><small>默认关闭，避免把自己的 FATE 列表全部播出。</small></div>${sw('shareFates', '共享危命目击')}</div>
      </div>
      <div class="set-block">
        <h3>与 Sonar 的边界</h3>
        <p class="block-sub">我不是猎神 不读取、复制或复用 Sonar 的私有凭据与协议签名；Sonar 保持独立安装即可。若以后 Sonar 提供公开 API 或明确授权，会作为独立适配器接入同一层 <code>IRelayTransport</code>。这不妨碍界面与功能保持同等完整。</p>
      </div>`;
  },

  about() {
    return `
      <div class="about-art">
        <svg class="brand-mark" viewBox="0 0 36 36" aria-hidden="true"><path d="M18 2.5 30.5 9.2v12.9L18 33.5 5.5 22.1V9.2Z" fill="none" stroke="currentColor" stroke-width="1.5"/><path d="M18 7.5 24.8 12 18 26.8 11.2 12Z" fill="currentColor" opacity=".94"/><circle cx="18" cy="13.8" r="1.7" fill="#14171c"/></svg>
        <div><h3>我不是猎神</h3><p>不是猎神，只是把可去的 S 怪摆上桌面。</p></div>
      </div>
      <p class="set-intro">我不是猎神 是 Sonar 的狩猎体验替代方案：保留自动上报 / 接收、聊天、声音、点击动作、过滤、地图传送和设置，把“找哪只值得去”变成一眼就能看懂的桌面。</p>
      <div class="set-block">
        <h3>这版原型</h3>
        <dl class="kv-list">
          <dt>版本</dt><dd>交互原型 v0.1 · 仅浏览器演示</dd>
          <dt>演示重点</dt><dd>47 只 S 级全量图鉴（13 只存活情报 + 34 只暂无情报）、可去分组、出发条件、设置</dd>
          <dt>数据</dt><dd>代表性演示数据，不是实机中继数据</dd>
          <dt>交互</dt><dd>搜索、筛选、排序、S/M/L 密度、拖动重排、详情抽屉、模拟新上报</dd>
        </dl>
      </div>
      <div class="set-block">
        <h3>哪些不是实机功能</h3>
        <p class="block-sub">所有“中继在线”“同步”“传送出发”“发送到聊天”的按钮反馈都是演示。游戏内的数据采集、中继连接、真实传送由后续的 Dalamud 实现负责；设计边界与实现路线见随附的《设计方案》。</p>
      </div>
      <div class="set-block">
        <h3>图标说明</h3>
        <p class="block-sub">常规 S 级 47 只全量，每只的大图标都直接取自它在游戏里的真实截图，再裁成统一的大图标：俄菲翁尼厄斯是长颈巨蛇、阿姆斯特朗是有角与臂炮的机甲、努纽努维是岩石巨像、布隆特斯是独眼巨人、阿格拉俄珀是孔雀状花鸟。没有存活报告的 34 只收在“暂无情报”折叠图鉴里，不会被删掉。截图来源与许可见随附 README；正式发行前应换成自截或已授权素材，但仍保持每个怪物 ID 一一对应真实外形。</p>
      </div>`;
  }
};
