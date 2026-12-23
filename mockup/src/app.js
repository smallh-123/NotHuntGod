'use strict';

/* ------------------------------------------------------------------
   我不是猎神 mockup · events, actions & app glue
------------------------------------------------------------------- */

function closeAllPopovers() {
  els.wherePop.hidden = true;
  els.wherePill.setAttribute('aria-expanded', 'false');
  els.legendPop.hidden = true;
  els.legendBtn.setAttribute('aria-expanded', 'false');
}
function togglePopover(pop, btn) {
  const shouldOpen = pop.hidden;
  closeAllPopovers();
  if (shouldOpen) {
    pop.hidden = false;
    btn.setAttribute('aria-expanded', 'true');
  }
}

function setTab(tab) {
  if (ui.tab === tab) return;
  ui.tab = tab;
  ui.filter = 'all';
  ui.query = '';
  closeDrawer();
  closeAllPopovers();
  renderAll();
  els.scroll.scrollTop = 0;
}

function setFilter(filter) {
  if (ui.filter === filter) return;
  ui.filter = filter;
  renderAll();
  els.scroll.scrollTop = 0;
}

function changeSort(mode) {
  if (!mode) return;
  const previous = ui.sort;
  if (mode === 'manual' && !ui.manualOrder.length) {
    ui.manualOrder = sortHunts(activeHunts(), previous).map(h => h.id);
  }
  ui.sort = mode;
  if (mode === 'manual') ensureManualOrder();
  renderAll();
}

function setDensity(density) {
  if (!['s', 'm', 'l'].includes(density)) return;
  ui.density = density;
  syncStaticControls();
}

function setWhere(key, value, announce = true) {
  if (!(key in ui.where) || ui.where[key] === value) return;
  ui.where[key] = value;
  syncWhereInputs();
  renderAll();
  if (ui.selectedId && els.drawer.classList.contains('open')) renderDetail(ui.selectedId, true);
  if (announce) {
    if (key === 'crossDc') {
      showMiniToast(value ? '跨区远行：已开启' : '跨区远行：已关闭',
        value ? '跨大区的 S 级会按跨区路线重算，并计入“可去”。' : '跨大区的 S 级恢复为“去不了”。');
    } else if (key === 'inDuty') {
      showMiniToast(value ? '演示：已进入副本' : '已离开副本（演示）',
        value ? '所有出发路线已暂停，可去数归零。' : '可去判定已经恢复。');
    }
  }
}

/* --- detail drawer ----------------------------------------------- */
function updateTileSelection() {
  $$('.tile', els.scroll).forEach(t => t.classList.toggle('selected', t.dataset.id === ui.selectedId));
}
function openDrawer(id) {
  const h = getHunt(id);
  if (!h || ui.removed.has(id) || ui.tab !== 'S') return;
  closeAllPopovers();
  ui.selectedId = id;
  renderDetail(id, false);
  els.drawer.classList.add('open');
  els.drawer.setAttribute('aria-hidden', 'false');
  els.scrim.classList.add('show');
  updateTileSelection();
}
function closeDrawer() {
  if (!ui.selectedId && !els.drawer.classList.contains('open')) return;
  ui.selectedId = null;
  clearTimeout(ui.clickTimer);
  els.drawer.classList.remove('open');
  els.drawer.setAttribute('aria-hidden', 'true');
  els.scrim.classList.remove('show');
  updateTileSelection();
}

function copyText(text) {
  try {
    if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
      navigator.clipboard.writeText(text).catch(() => {});
    }
  } catch (_) { /* clipboard is not available for local files in some browsers */ }
}

function markHunt(id) {
  const h = getHunt(id);
  if (!h) return;
  showMiniToast('已在地图上标点（演示）', `${h.name} · ${h.zone} · X:${h.x.toFixed(1)} Y:${h.y.toFixed(1)}`);
}
function shareChat(id) {
  const h = getHunt(id);
  if (!h) return;
  const line = `[我不是猎神] ${h.rank} ${h.name} · ${h.zone} (${h.x.toFixed(1)}, ${h.y.toFixed(1)}) <${h.world}> · ${fmtAge(ageOf(h))}`;
  showMiniToast('已发送到聊天（演示）', line);
}
function goHunt(id) {
  const h = getHunt(id);
  if (!h) return;
  const r = reachOf(h);
  if (r.group !== 'ready') return;
  const route = buildRoute(h, r);
  const summary = route.steps.map(s => s.title).join(' → ');
  showMiniToast('已发出“出发”请求（演示）', `${summary} · 约 ${fmtClock(r.etaSec)}`);
}

function handleDrawerAction(action, id) {
  const h = getHunt(id);
  if (!h) return;
  switch (action) {
    case 'close': closeDrawer(); break;
    case 'go': goHunt(id); break;
    case 'flag': markHunt(id); break;
    case 'chat': shareChat(id); break;
    case 'copy': {
      const coord = `X:${h.x.toFixed(1)} Y:${h.y.toFixed(1)} · ${h.zone}`;
      copyText(coord);
      showMiniToast('已复制坐标（演示）', coord);
      break;
    }
    case 'pin': {
      h.pinned = !h.pinned;
      renderAll();
      renderDetail(id, true);
      showMiniToast(h.pinned ? `已置顶 ${h.name}` : `已取消置顶 ${h.name}`, '置顶的卡片会排在所在分组的最前面。');
      break;
    }
    case 'mute': {
      h.muted = !h.muted;
      renderAll();
      renderDetail(id, true);
      showMiniToast(h.muted ? `已静音 ${h.name}` : `已取消静音 ${h.name}`,
        h.muted ? '不再为它播放声音；卡片仍会留在列表里。' : '恢复这只 S 级的声音提醒。');
      break;
    }
    case 'remove': {
      ui.removed.add(id);
      closeDrawer();
      renderAll();
      showMiniToast('已从列表移除', `${h.name} 会在“重新同步”后恢复（演示）。`);
      break;
    }
    case 'refresh-one': {
      h.baseAge = 2;
      h.ageAt = Date.now();
      h.isNew = false;
      renderAll();
      renderDetail(id, true);
      const nr = reachOf(h);
      showMiniToast('已刷新确认时间', `${h.name}：${nr.label}${nr.group === 'wait' ? ' · ' + nr.etaText : ''}`);
      break;
    }
    case 'activate-hunt': {
      activateHunt(h, 1);
      renderAll();
      renderDetail(id, true);
      const nr = reachOf(h);
      showMiniToast('已模拟收到上报', `${h.name}：${nr.label}${nr.group === 'wait' ? ' · ' + nr.etaText : ''}`);
      break;
    }
    case 'enable-cross': setWhere('crossDc', true); break;
    case 'leave-duty': setWhere('inDuty', false); break;
    default: break;
  }
}

function handleEmptyAction(action) {
  switch (action) {
    case 'back-s': setTab('S'); break;
    case 'refresh': refreshAll(); break;
    case 'clear-search':
      ui.query = '';
      els.searchInput.value = '';
      refreshList();
      els.searchInput.focus();
      break;
    case 'all': setFilter('all'); break;
    case 'leave-duty': setWhere('inDuty', false); break;
    default: break;
  }
}

/* --- demo events -------------------------------------------------- */
function showNewHuntToast(h) {
  const r = reachOf(h);
  showToast({
    kicker: `新上报 · ${r.label}`,
    title: `${h.name} · ${h.zone}`,
    sub: `${h.world} · X:${h.x.toFixed(1)} Y:${h.y.toFixed(1)} · 刚刚确认`,
    art: h.art,
    artStyleInline: artVars(h, r.mode),
    timeout: 10000,
    actions: [
      { label: '看详情', fn: () => openDrawer(h.id) },
      { label: '地图标点', fn: () => markHunt(h.id) }
    ]
  });
}

function activateHunt(h, ageSec = 1) {
  ui.removed.delete(h.id);
  h.active = true;
  h.baseAge = ageSec;
  h.ageAt = Date.now();
  h.isNew = true;
  h.foundAgo = 2;
  h.hp = h.hp || 100;
  h.players = h.players || (18 + (h.baseOrder || 0) % 17);
  h.confirmers = Math.max(h.confirmers || 0, 3);
  if (!h.lastKill || h.lastKill === '—') h.lastKill = '未知（演示）';
}

function simulateNewReport() {
  const h = getHunt(NEW_HUNT_ID);
  if (!h) return;
  activateHunt(h, 0);
  if (ui.tab !== 'S') {
    ui.tab = 'S';
    ui.filter = 'all';
    ui.query = '';
    closeDrawer();
  } else if (ui.filter === 'blocked' || ui.filter === 'wait' || ui.filter === 'inactive') {
    ui.filter = 'all';
  }
  if (ui.sort === 'manual' && ui.manualOrder.length) {
    ui.manualOrder = ui.manualOrder.filter(id => id !== h.id);
    ui.manualOrder.unshift(h.id);
  }
  renderAll();
  showNewHuntToast(h);
}

function refreshAll() {
  closeAllPopovers();
  closeDrawer();
  const now = Date.now();
  ui.data = BASE_HUNTS.map(h => makeRuntime(h, now));
  ui.removed.clear();
  ui.manualOrder = [];
  ui.lastSyncAt = now;
  els.syncLabel.textContent = `同步于 ${timeOfDay(now)}`;
  renderAll();
  showMiniToast('已重新同步中继（演示）', 'S 级演示数据已刷新，演练计时重新开始。');
}

/* --- settings ----------------------------------------------------- */
function renderSettings(tab = ui.settingsTab) {
  if (!SETTINGS_TEMPLATES[tab]) tab = 'general';
  ui.settingsTab = tab;
  els.settingsTitle.textContent = SETTINGS_TITLES[tab] || '设置';
  els.settingsNav.innerHTML = SETTINGS_TABS.map(t =>
    `<button type="button" class="snav${t.id === tab ? ' active' : ''}" data-settings-tab="${t.id}" aria-current="${t.id === tab ? 'page' : 'false'}"><span class="nav-ico" aria-hidden="true">${t.icon}</span>${t.label}</button>`
  ).join('');
  els.settingsBody.innerHTML = SETTINGS_TEMPLATES[tab]();
  els.settingsBody.scrollTop = 0;
}
function setSettingsTab(tab) {
  if (!SETTINGS_TEMPLATES[tab] || tab === ui.settingsTab) return;
  renderSettings(tab);
}
function openSettings(tab = 'general') {
  closeAllPopovers();
  if (ui.selectedId) closeDrawer();
  ui.settingsOpen = true;
  ui.settingsTab = SETTINGS_TEMPLATES[tab] ? tab : 'general';
  renderSettings(ui.settingsTab);
  els.settingsLayer.classList.add('open');
  els.settingsLayer.setAttribute('aria-hidden', 'false');
}
function closeSettings() {
  ui.settingsOpen = false;
  els.settingsLayer.classList.remove('open');
  els.settingsLayer.setAttribute('aria-hidden', 'true');
}
function setScope(rank, value) {
  if (!ui.receiveScope.hasOwnProperty(rank)) return;
  if (!SCOPE_CHOICES.some(([val]) => val === value)) return;
  ui.receiveScope[rank] = value;
  $$(`[data-scope="${rank}"]`, els.settingsBody).forEach(btn => {
    const on = btn.dataset.scopeVal === value;
    btn.classList.toggle('on', on);
    btn.setAttribute('aria-pressed', String(on));
  });
}
function handlePrefAction(action) {
  if (action === 'test-sound') {
    const range = els.settingsBody.querySelector('[data-range-output]');
    const volume = range ? range.value : '55';
    showMiniToast('试听声音（演示）', `hunt_s.ogg · 音量 ${volume}% · 原型不播放音频。`);
  } else if (action === 'reconnect') {
    showMiniToast('正在重新连接中继（演示）', '原型不会建立真实网络连接。');
  }
}

/* --- drag to reorder (Windows desktop-like manual sort) ---------- */
function bindTileDrag() {
  $$('.tile', els.scroll).forEach(tile => {
    tile.addEventListener('dragstart', e => {
      const mode = ui.sort;
      if (mode === 'manual') ensureManualOrder();
      else ui.manualOrder = sortHunts(activeHunts(), mode).map(h => h.id);
      ui.dragFrom = tile.dataset.id;
      if (e.dataTransfer) {
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', tile.dataset.id);
      }
      tile.classList.add('dragging');
    });
    tile.addEventListener('dragend', () => {
      tile.classList.remove('dragging');
      ui.dragFrom = null;
      $$('.tile.drag-over', els.scroll).forEach(t => t.classList.remove('drag-over'));
    });
    tile.addEventListener('dragover', e => {
      e.preventDefault();
      if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
      tile.classList.add('drag-over');
    });
    tile.addEventListener('dragleave', () => tile.classList.remove('drag-over'));
    tile.addEventListener('drop', e => {
      e.preventDefault();
      tile.classList.remove('drag-over');
      const from = ui.dragFrom || (e.dataTransfer && e.dataTransfer.getData('text/plain'));
      const to = tile.dataset.id;
      ui.dragFrom = null;
      if (!from || from === to) return;
      const fh = getHunt(from), th = getHunt(to);
      if (!fh || !th) return;
      if (reachOf(fh).group !== reachOf(th).group) {
        showMiniToast('只能在同一分组里拖动', '不同分组的位置由“可去”状态决定。');
        return;
      }
      if (!ui.manualOrder.length) ensureManualOrder();
      const arr = ui.manualOrder.filter(id => id !== from);
      const idx = arr.indexOf(to);
      arr.splice(idx < 0 ? arr.length : idx, 0, from);
      ui.manualOrder = arr;
      ui.sort = 'manual';
      ui.suppressClickUntil = Date.now() + 420;
      renderAll();
      showMiniToast('已改为手动排序', '顺序按你的拖放保存，不会再自动跳动。');
    });
  });
}

/* --- clock -------------------------------------------------------- */
function updateAgesInDom() {
  $$('.js-age').forEach(el => {
    const h = getHunt(el.dataset.id);
    if (h) el.textContent = fmtAge(ageOf(h));
  });
}
function tick() {
  updateAgesInDom();
  let changed = false;
  for (const h of ui.data) {
    if (ui.removed.has(h.id)) continue;
    if (ui.lastModes.get(h.id) !== reachOf(h).mode) { changed = true; break; }
  }
  if (changed) {
    renderAll();
    if (ui.selectedId && els.drawer.classList.contains('open')) renderDetail(ui.selectedId, true);
  }
}

/* --- event wiring ------------------------------------------------- */
function bindEvents() {
  $id('relayPill').addEventListener('click', () => openSettings('relay'));
  $id('settingsBtn').addEventListener('click', () => openSettings('general'));
  $id('bellBtn').addEventListener('click', simulateNewReport);
  $id('refreshBtn').addEventListener('click', refreshAll);

  els.wherePill.addEventListener('click', e => {
    e.stopPropagation();
    togglePopover(els.wherePop, els.wherePill);
  });
  els.legendBtn.addEventListener('click', e => {
    e.stopPropagation();
    togglePopover(els.legendPop, els.legendBtn);
  });

  els.rankTabs.addEventListener('click', e => {
    const b = e.target.closest('[data-tab]');
    if (b) setTab(b.dataset.tab);
  });
  els.reachFilters.addEventListener('click', e => {
    const b = e.target.closest('[data-filter]');
    if (b) setFilter(b.dataset.filter);
  });
  els.sortSel.addEventListener('change', () => changeSort(els.sortSel.value));
  els.viewToggle.addEventListener('click', e => {
    const b = e.target.closest('[data-view]');
    if (!b) return;
    ui.view = b.dataset.view;
    els.app.dataset.view = ui.view;
    $$('[data-view]', els.viewToggle).forEach(x => x.classList.toggle('active', x === b));
  });
  els.sizeSwitch.addEventListener('click', e => {
    const b = e.target.closest('[data-size]');
    if (b) setDensity(b.dataset.size);
  });

  els.searchInput.addEventListener('input', () => {
    ui.query = els.searchInput.value;
    els.searchClear.hidden = !ui.query;
    refreshList();
  });
  els.searchClear.addEventListener('click', () => {
    ui.query = '';
    els.searchInput.value = '';
    els.searchClear.hidden = true;
    refreshList();
    els.searchInput.focus();
  });

  els.scroll.addEventListener('click', e => {
    if (Date.now() < (ui.suppressClickUntil || 0)) return;
    const toggle = e.target.closest('[data-toggle-group]');
    if (toggle) {
      const key = toggle.dataset.toggleGroup;
      ui.collapsed[key] = !ui.collapsed[key];
      renderGroups(buildView());
      return;
    }
    const emptyBtn = e.target.closest('[data-empty-action]');
    if (emptyBtn) {
      handleEmptyAction(emptyBtn.dataset.emptyAction);
      return;
    }
    const tile = e.target.closest('.tile');
    if (!tile) return;
    if (e.detail === 0) {
      openDrawer(tile.dataset.id);
    } else if (e.detail === 1) {
      clearTimeout(ui.clickTimer);
      ui.clickTimer = setTimeout(() => openDrawer(tile.dataset.id), 210);
    } else {
      clearTimeout(ui.clickTimer);
    }
  });
  els.scroll.addEventListener('dblclick', e => {
    const tile = e.target.closest('.tile');
    if (!tile) return;
    clearTimeout(ui.clickTimer);
    e.preventDefault();
    markHunt(tile.dataset.id);
  });

  els.scrim.addEventListener('click', closeDrawer);
  els.drawer.addEventListener('click', e => {
    const b = e.target.closest('[data-action]');
    if (b) handleDrawerAction(b.dataset.action, ui.selectedId);
  });

  els.settingsLayer.addEventListener('click', e => {
    if (e.target === els.settingsLayer || e.target.classList.contains('modal-scrim') || e.target.closest('[data-close-settings]')) {
      closeSettings();
      return;
    }
    const nav = e.target.closest('[data-settings-tab]');
    if (nav) { setSettingsTab(nav.dataset.settingsTab); return; }
    const scope = e.target.closest('[data-scope]');
    if (scope) { setScope(scope.dataset.scope, scope.dataset.scopeVal); return; }
    const density = e.target.closest('[data-set-density]');
    if (density) { setDensity(density.dataset.setDensity); return; }
    const action = e.target.closest('[data-pref-action]');
    if (action) { handlePrefAction(action.dataset.prefAction); return; }
  });

  els.settingsBody.addEventListener('input', e => {
    if (e.target.matches('[data-range-output]')) {
      const out = $id(e.target.dataset.rangeOutput);
      if (out) out.textContent = `${e.target.value}%`;
    }
  });

  // One delegated handler for every generated checkbox / select in the app.
  document.addEventListener('change', e => {
    const t = e.target;
    if (!t || !t.matches) return;
    if (t.matches('[data-toggle]')) {
      setWhere(t.dataset.toggle, t.checked, true);
    } else if (t.matches('[data-pref]')) {
      ui.prefs[t.dataset.pref] = t.checked;
    } else if (t.matches('[data-set-sort]')) {
      changeSort(t.value);
    } else if (t.matches('[data-pref-select]')) {
      ui.prefs[t.dataset.prefSelect] = t.value;
    }
  });

  document.addEventListener('click', e => {
    const open = e.target.closest('[data-open-settings]');
    if (open) {
      openSettings(open.dataset.openSettings);
      return;
    }
    if (!e.target.closest('.anchor')) closeAllPopovers();
  });

  document.addEventListener('keydown', e => {
    if (e.key === 'Escape') {
      if (ui.settingsOpen) closeSettings();
      else if (ui.selectedId || els.drawer.classList.contains('open')) closeDrawer();
      else closeAllPopovers();
      return;
    }
    if (e.key === '/' && !e.ctrlKey && !e.metaKey && !e.altKey && !ui.settingsOpen && !ui.selectedId) {
      const ae = document.activeElement;
      const tag = ae && ae.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (ae && ae.isContentEditable)) return;
      e.preventDefault();
      els.searchInput.focus();
      els.searchInput.select();
    }
  });
}

/* --- boot --------------------------------------------------------- */
function init() {
  const now = Date.now();
  ui.startedAt = now;
  ui.lastSyncAt = now;
  ui.data = BASE_HUNTS.map(h => makeRuntime(h, now));
  els.syncLabel.textContent = `同步于 ${timeOfDay(now)}`;
  bindEvents();
  renderAll();
  setInterval(tick, 1000);
}

init();
