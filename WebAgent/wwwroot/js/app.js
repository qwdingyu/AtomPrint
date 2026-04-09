// --- Identity & Auth Module ---
const AUTH_TOKEN_STORAGE_KEY = 'bt_at_p';
const AUTH_API_KEY_STORAGE_KEY = 'bt_apikey';

function normalizeBearerToken(token) {
    const value = (token || '').trim();
    if (!value) return '';
    return value.replace(/^Bearer\s+/i, '').trim();
}

const authStatus = {
    user: null,
    role: 'Visitor',
    token: normalizeBearerToken(localStorage.getItem(AUTH_TOKEN_STORAGE_KEY) || ''),
    apiKey: (localStorage.getItem(AUTH_API_KEY_STORAGE_KEY) || '').trim()
};
const serverResponseState = {
    lastTimestampMs: null
};

const nativeFetch = window.fetch.bind(window);

function isInternalApiUrl(url) {
    if (!url) return false;
    const rawUrl = url instanceof Request ? url.url : url;

    try {
        const normalized = new URL(rawUrl, window.location.origin);
        return normalized.origin === window.location.origin && normalized.pathname.startsWith('/api/');
    } catch {
        return false;
    }
}

function buildAuthHeaders(originalHeaders) {
    const headers = new Headers(originalHeaders || {});

    if (authStatus.apiKey && !headers.has('X-Atom-ApiKey') && !headers.has('X-API-KEY')) {
        headers.set('X-Atom-ApiKey', authStatus.apiKey);
    }

    const token = normalizeBearerToken(authStatus.token);
    if (token && !headers.has('Authorization')) {
        headers.set('Authorization', `Bearer ${token}`);
    }

    if (!headers.has('Accept-Language') && typeof currentLang === 'string' && currentLang) {
        headers.set('Accept-Language', currentLang);
    }

    return headers;
}

function parseServerTimestampMs(raw) {
    const text = (raw || '').trim();
    if (!text) return null;
    const parsed = Date.parse(text);
    return Number.isFinite(parsed) ? parsed : null;
}

function formatTimeWithMs(ms) {
    const date = new Date(ms);
    const pad = (value, size = 2) => String(value).padStart(size, '0');
    return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.${pad(date.getMilliseconds(), 3)}`;
}

function trackServerResponse(url, response) {
    const badge = document.getElementById('server-response-indicator');
    if (!badge || !response) return;

    const timestampMs = parseServerTimestampMs(response.headers.get('X-Server-Time-Utc'));
    if (timestampMs == null) return;

    const delta = serverResponseState.lastTimestampMs == null
        ? null
        : Math.max(0, timestampMs - serverResponseState.lastTimestampMs);
    const deltaText = delta == null ? '首个响应' : `+${delta}ms`;
    badge.textContent = `API ${formatTimeWithMs(timestampMs)} (${deltaText})`;

    try {
        const normalized = new URL(url instanceof Request ? url.url : url, window.location.origin);
        badge.title = `最近响应: ${normalized.pathname} | HTTP ${response.status}`;
    } catch {
        badge.title = `最近响应: HTTP ${response.status}`;
    }

    serverResponseState.lastTimestampMs = timestampMs;
}

async function secureFetch(url, options = {}) {
    const requestOptions = { ...options };
    const internalApi = isInternalApiUrl(url);
    if (internalApi) {
        requestOptions.headers = buildAuthHeaders(options.headers);
    }

    const response = await nativeFetch(url, requestOptions);
    if (internalApi) {
        if (response.status === 401) {
            openLoginModal();
        } else if (response.status === 403) {
            showToast(T('msg_no_permission'), 'error');
            openLoginModal();
        }
        trackServerResponse(url, response);
    }

    return response;
}

async function initAuth() {
    if (authStatus.token || authStatus.apiKey) {
        try {
            const res = await secureFetch('/api/auth/me');
            const json = await readObjectJson(res);
            if (json.success && json.data.username) {
                authStatus.user = json.data.username;
                authStatus.role = json.data.role;
                if (authStatus.apiKey) {
                    sdk.setApiKey(authStatus.apiKey);
                }
                if (authStatus.token) {
                    sdk.setBearerToken(authStatus.token);
                }
            } else {
                authStatus.token = '';
                localStorage.removeItem(AUTH_TOKEN_STORAGE_KEY);
            }
        } catch (e) {
            console.error('Auth verification failed', e);
        }
    }
    updateAuthUI();
}

function updateAuthUI() {
    const badge = document.getElementById('role-badge');
    const name = document.getElementById('display-name');
    if (!badge || !name) return;

    if (authStatus.user) {
        const roleKey = 'auth_' + authStatus.role.toLowerCase();
        badge.setAttribute('data-i18n', roleKey);
        badge.innerText = authStatus.role; // 备选
        badge.className = 'badge badge-auth';
        name.innerText = authStatus.user.toUpperCase();
        name.className = 'display-name-auth';
    } else {
        badge.setAttribute('data-i18n', 'auth_visitor');
        badge.innerText = 'Visitor';
        badge.className = 'badge badge-outline role-badge-default';
        name.innerText = 'GUEST';
        name.className = 'display-name-default';
    }
    applyTranslations();
}

function openLoginModal() {
    document.getElementById('login-modal').classList.add('is-open');
}

function closeLoginModal() {
    document.getElementById('login-modal').classList.remove('is-open');
}

async function performLogin() {
    const u = document.getElementById('login-username').value;
    const p = document.getElementById('login-password').value;
    if (!u || !p) return showToast('请输入账号和密码', 'warning');
    
    const btn = document.getElementById('btn-do-login');
    btn.disabled = true;
    btn.innerText = '正在验证...';

    try {
        const res = await secureFetch('/api/auth/login', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ username: u, password: p })
        });
        const json = await readObjectJson(res);
        if (json.success) {
            authStatus.user = json.data.username;
            authStatus.role = json.data.role;
            authStatus.token = normalizeBearerToken(json.data.token || '');
            localStorage.setItem(AUTH_TOKEN_STORAGE_KEY, authStatus.token);
            sdk.setBearerToken(authStatus.token);
            showToast('欢迎回来, ' + u);
            closeLoginModal();
            updateAuthUI();
            location.reload(); // 简单粗暴，刷新以应用权限 (可选)
        } else {
            showToast('登录失败: ' + json.message, 'error');
        }
    } catch (e) {
        showToast('登录异常: ' + e.message, 'error');
    } finally {
        btn.disabled = false;
        btn.innerText = '确认登入';
    }
}

function logout() {
    authStatus.user = null;
    authStatus.role = 'Visitor';
    authStatus.token = '';
    localStorage.removeItem(AUTH_TOKEN_STORAGE_KEY);
    sdk.setBearerToken('');
    updateAuthUI();
    location.reload();
}

// --- UI Controller ---
function toggleSidebar() {
    document.body.classList.toggle('sidebar-collapsed');
}

async function apiFetch(url, options = {}) {
    const res = await secureFetch(url, options);
    return res;
}

// 统一 JSON 解析助手：降低重复代码，同时避免偶发的非 JSON 响应直接打断流程。
async function readObjectJson(response) {
    try {
        const parsed = await response.json();
        if (parsed && typeof parsed === 'object') {
            return parsed;
        }

        return {};
    } catch {
        return {};
    }
}

async function readArrayJson(response) {
    try {
        const parsed = await response.json();
        return Array.isArray(parsed) ? parsed : [];
    } catch {
        return [];
    }
}

const sdk = new AtomPrint('', {
    bearerToken: authStatus.token,
    apiKey: authStatus.apiKey
});
// --- Globals ---
let selectedScenario = null;
let lastStatuses = {}; 
let printerConfigs = [];
let currentTemplates = [];

// --- Navigation ---
function showTab(id) {
    document.querySelectorAll('.tab-content').forEach(c => c.classList.remove('active'));
    document.querySelectorAll('.nav-item').forEach(a => a.classList.remove('active'));
    
    const targetTab = document.getElementById('tab-' + id);
    const targetNav = document.getElementById('nav-' + id);
    
    if (targetTab) targetTab.classList.add('active');
    if (targetNav) targetNav.classList.add('active');
    
    refreshData(id);
}

function bindDeclarativeActions() {
    document.addEventListener('click', (event) => {
        const actionEl = event.target.closest('[data-action]');
        if (!actionEl) return;

        const action = actionEl.dataset.action || '';
        if (!action) return;

        switch (action) {
            case 'reload-page':
                location.reload();
                break;
            case 'show-tab':
                if (actionEl.dataset.tab) showTab(actionEl.dataset.tab);
                break;
            case 'toggle-sidebar':
                toggleSidebar();
                break;
            case 'toggle-lang-menu':
                toggleLangMenu(event);
                break;
            case 'set-language':
                if (actionEl.dataset.lang) setLanguage(actionEl.dataset.lang);
                break;
            case 'open-login-modal':
                openLoginModal();
                break;
            case 'preview-current-job':
                previewCurrentJob();
                break;
            case 'execute-smart-print':
                executeSmartPrint();
                break;
            case 'simulate-load':
                simulateLoad();
                break;
            case 'load-hardware':
                loadHardware();
                break;
            case 'save-printer':
                savePrinter();
                break;
            case 'preview-template':
                previewTemplate();
                break;
            case 'validate-template':
                validateTemplate();
                break;
            case 'print-template':
                printTemplateToDevice();
                break;
            case 'save-template':
                saveTemplate();
                break;
            case 'load-modbus-mappings':
                loadModbusMappings();
                break;
            case 'add-io-trigger':
                addIoTrigger();
                break;
            case 'clear-live-console':
                clearLiveConsole();
                break;
            case 'load-logs':
                loadLogs(Number(actionEl.dataset.page || '1'));
                break;
            case 'change-log-page':
                changeLogPage(Number(actionEl.dataset.delta || '0'));
                break;
            case 'load-hardware-events':
                loadHardwareEvents();
                break;
            case 'print-pdf-file':
                printPdfFile();
                break;
            case 'run-discovery':
                runDiscovery();
                break;
            case 'save-webhook':
                saveWebhook();
                break;
            case 'send-maint-command':
                sendMaintCommand(actionEl.dataset.mode || 'text');
                break;
            case 'clear-maint-console':
                clearMaintConsole();
                break;
            case 'maint-action':
                maintAction(actionEl.dataset.kind || '');
                break;
            case 'fetch-deep-diagnostic':
                fetchDeepDiagnostic();
                break;
            case 'load-system-params':
                loadSystemParams();
                break;
            case 'save-system-param':
                saveSystemParam();
                break;
            case 'delete-io-trigger':
                deleteIoTrigger(actionEl.dataset.id || '');
                break;
            case 'add-modbus-mapping':
                addModbusMapping(actionEl.dataset.templateName || '', actionEl.dataset.variableName || '');
                break;
            case 'delete-modbus-mapping':
                deleteModbusMapping(actionEl.dataset.templateName || '', actionEl.dataset.variableName || '');
                break;
            case 'delete-webhook':
                deleteWebhook(actionEl.dataset.id || '');
                break;
            case 'edit-system-param':
                editSystemParam(actionEl.dataset.key || '');
                break;
            case 'delete-system-param':
                deleteSystemParam(actionEl.dataset.key || '');
                break;
            case 'test-print-by-id': {
                const printerId = actionEl.dataset.printerId || '';
                const printer = printerConfigs.find(p => p.id === printerId);
                if (printer) {
                    testPrint(printer.name, printer.address, printer.type, printer.protocol);
                }
                break;
            }
            case 'run-diagnostics-by-id': {
                const printerId = actionEl.dataset.printerId || '';
                const printer = printerConfigs.find(p => p.id === printerId);
                if (printer) {
                    runDiagnostics(printer.id, printer.name, printer.address, printer.type, printer.protocol);
                }
                break;
            }
            case 'delete-printer-by-id': {
                const printerId = actionEl.dataset.printerId || '';
                if (printerId) {
                    deletePrinter(printerId);
                }
                break;
            }
            case 'close-preview-modal':
                closePreviewModal();
                break;
            case 'close-login-modal':
                closeLoginModal();
                break;
            case 'perform-login':
                performLogin();
                break;
            default:
                break;
        }
    });

    document.addEventListener('change', (event) => {
        const actionEl = event.target.closest('[data-action]');
        if (!actionEl) return;

        const action = actionEl.dataset.action || '';
        switch (action) {
            case 'on-modbus-template-change':
                onModbusTemplateChange();
                break;
            case 'reset-live-logs':
                resetLiveLogs();
                break;
            case 'inspect-printer':
                inspectPrinter();
                break;
            default:
                break;
        }
    });
}

// --- Live Monitor Module (WebSocket Enhanced) ---
let lastLiveLogId = 0;
let currentLiveFilter = '';
let connection = null;
let livePollingTimer = null;
let liveStatusPollingTimer = null;

async function startSignalR() {
    if (connection && connection.state === "Connected") return;

    if (!window.signalR || !window.signalR.HubConnectionBuilder) {
        console.warn('SignalR script unavailable. Live monitor will use polling fallback only.');
        return;
    }

    connection = new signalR.HubConnectionBuilder()
        .withUrl("/hubs/monitoring")
        .withAutomaticReconnect()
        .build();

    connection.on("ReceiveLog", (entry) => {
        // 增量追加日志
        if (currentLiveFilter && entry.address !== currentLiveFilter) return;
        addLogToConsole(entry);
    });

    connection.on("ReceiveStatusUpdate", (data) => {
        // 全量刷新设备网格
        renderPrinterGrid(data);
    });

    try {
        await connection.start();
        console.log("📡 SignalR Connected.");
    } catch (err) {
        console.error("SignalR Connection Error: ", err);
        setTimeout(startSignalR, 5000);
    }
}

function initLiveMonitor() {
    // 1. 启动实时通讯链路
    startSignalR();

    // 2. 首屏数据初始化 (HTTP 拉取一次历史数据)
    refreshActivePrinters();
    refreshLiveLogs();

    // CDN 受限或离线环境下，使用轮询兜底，保证监控页可用。
    if (!window.signalR || !window.signalR.HubConnectionBuilder) {
        if (!livePollingTimer) {
            livePollingTimer = setInterval(() => {
                refreshLiveLogs();
            }, 3000);
        }

        if (!liveStatusPollingTimer) {
            liveStatusPollingTimer = setInterval(() => {
                refreshActivePrinters();
            }, 5000);
        }
    }
}

// 渲染日志到控制台 (支持内存去重与滚动)
function addLogToConsole(log) {
    // 防止重复 (基于 ID)
    if (log.id <= lastLiveLogId) return; 
    lastLiveLogId = log.id;

    const consoleDiv = document.getElementById('live-console');
    if (!consoleDiv) return;

    // Check and clear placeholder if present
    if (consoleDiv.querySelector('.loader') || consoleDiv.innerText.includes('同步') || consoleDiv.innerText.includes('连接')) {
        consoleDiv.innerHTML = '';
    }

    const timeStr = new Date(log.timestamp).toLocaleTimeString();
    const line = document.createElement('div');
    line.className = 'terminal-line';
    const levelClass = `terminal-lvl-${log.level.toLowerCase()}`;
    
    line.innerHTML = `
        <span class="terminal-ts">${timeStr}</span>
        <span class="terminal-addr">${log.address || '-'}</span>
        <span class="terminal-lvl ${levelClass}">${log.level}</span>
        <span class="terminal-msg">${log.message}</span>
        ${log.taskId ? `<span class="job-tag" title="${log.taskId}">[Job:${log.taskId.substring(0,6)}]</span>` : ''}
    `;
    
    consoleDiv.appendChild(line);

    // 保持最大行数，防止浏览器卡顿
    if (consoleDiv.children.length > 200) {
        consoleDiv.removeChild(consoleDiv.firstChild);
    }

    // Auto-scroll logic: only if checked or at bottom (simplified here to match previous behavior check)
    // The previous code checked a checkbox 'auto-scroll-check' which I don't see in HTML, 
    // but assuming it might exist or defaulting to scroll.
    // The previous code: if (document.getElementById('auto-scroll-check').checked)
    // I will keep it but add a safety check or better default.
    const scrollCheck = document.getElementById('auto-scroll-check');
    if (!scrollCheck || scrollCheck.checked) {
        consoleDiv.scrollTop = consoleDiv.scrollHeight;
    }
}

async function refreshActivePrinters() {
    const res = await apiFetch('/api/monitoring/printers-status');
    const json = await readObjectJson(res);
    if (!json.success) return;
    renderPrinterGrid(json.data);
}

function renderPrinterGrid(printerList) {
    const grid = document.getElementById('live-printer-grid');
    const filterSelect = document.getElementById('live-filter-address');
    if (!grid || !filterSelect) return;

    // Update Filter Select if empty (or count mismatch)
    if (filterSelect.options.length <= 1 || filterSelect.options.length - 1 !== printerList.length) {
        const currentVal = filterSelect.value;
        filterSelect.innerHTML = `<option value="">-- ${T('all_printers') || '所有设备日志'} --</option>`;
        printerList.forEach(p => {
            const op = document.createElement('option');
            op.value = p.address;
            op.innerText = `${p.name} (${p.address})`;
            filterSelect.appendChild(op);
        });
        filterSelect.value = currentVal;
    }

    grid.innerHTML = '';
    printerList.forEach(p => {
        const isActive = currentLiveFilter === p.address;
        const card = document.createElement('div');
        const isOffline = p.status === 'Offline' || p.isOffline;
        const isStandby = p.status === 'Standby' || p.status === 'Idle';
        const isBusy = p.status === 'Busy';
        
        let statusClass = 'online';
        if (isOffline) statusClass = 'offline';
        else if (isStandby) statusClass = 'standby';
        else if (isBusy) statusClass = 'online'; // Busy 也是 Online
        
        card.className = `live-printer-card ${statusClass} ${isActive ? 'active' : ''}`;
        card.innerHTML = `
            <div class="live-card-head">
                <span class="live-card-state">${p.status.toUpperCase()}</span>
                <span class="status-dot"></span>
            </div>
            <div class="live-card-name">${p.name}</div>
            <div class="live-card-address">${p.address}</div>
            ${p.healthSummary ? `<div class="live-card-health">● ${p.healthSummary}</div>` : ''}
            <div class="live-card-metrics">
                <span>Jobs: ${p.activeJobs}</span>
                <span>${p.lastUsed ? new Date(p.lastUsed).toLocaleTimeString() : '-'}</span>
            </div>
        `;
        card.onclick = () => {
            currentLiveFilter = (currentLiveFilter === p.address) ? '' : p.address;
            filterSelect.value = currentLiveFilter;
            renderPrinterGrid(printerList); // Re-render to update active state
            // Also clear console if needed or mark logs. For now just filter future logs.
            const con = document.getElementById('live-console');
            if (con) con.innerHTML = ''; // Start fresh
            refreshLiveLogs(); // Reload logs for filter
        };
        grid.appendChild(card);
    });
}

function resetLiveLogs() {
    lastLiveLogId = 0;
    const con = document.getElementById('live-console');
    con.innerHTML = '<div class="placeholder-note">清屏并重新连接流... 📡</div>';
    currentLiveFilter = document.getElementById('live-filter-address').value;
}

function clearLiveConsole() {
    const con = document.getElementById('live-console');
    con.innerHTML = '';
}

async function refreshLiveLogs() {
    const url = `/api/monitoring/live?lastId=${lastLiveLogId}&address=${encodeURIComponent(currentLiveFilter)}`;
    try {
        const res = await apiFetch(url);
        const json = await readObjectJson(res);
        if (!json.success) return;

        const con = document.getElementById('live-console');
        if (!con) return;

        // If it was the placeholder, clear it. 
        // We check for the loader class or specific keywords from index.html ("正在同步", "连接")
        const hasLoader = con.querySelector('.loader') || con.innerText.includes('同步') || con.innerText.includes('连接');
        
        if (hasLoader) {
            con.innerHTML = '';
            // If success but no data (and we are clearing loader), show "No logs"
            if (json.data.length === 0) {
                 con.innerHTML = '<div class="placeholder-note-lg">暂无实时日志数据</div>';
            }
        }

        json.data.forEach(log => {
            const line = document.createElement('div');
            line.className = 'terminal-line';
            
            const time = new Date(log.timestamp).toLocaleTimeString();
            const levelClass = `terminal-lvl-${log.level.toLowerCase()}`;
            
            line.innerHTML = `
                <span class="terminal-ts">${time}</span>
                <span class="terminal-addr">${log.address}</span>
                <span class="terminal-lvl ${levelClass}">${log.level}</span>
                <span class="terminal-msg">${log.message}</span>
                ${log.taskId ? `<span class="job-tag" title="${log.taskId}">[Job:${log.taskId.substring(0,6)}]</span>` : ''}
            `;
            con.appendChild(line);
            lastLiveLogId = log.id;
        });

        // Scroll to bottom
        con.scrollTop = con.scrollHeight;
    } catch (e) {
        console.error('Failed to pull live logs', e);
    }
}

/**
 * 切换多语言下拉菜单的显示状态
 */
/**
 * 切换多语言下拉菜单的显示状态 (彻底排查并优化)
 */
function toggleLangMenu(event) {
    if (event) {
        event.stopPropagation();
        event.preventDefault();
    }
    const drop = document.getElementById('lang-dropdown');
    if (drop) {
        drop.classList.toggle('active');
    }
}

/**
 * 更新语言下拉菜单的 UI 状态（显示的国旗和文字）
 */
function updateLangUI() {
    const flagEl = document.getElementById('current-lang-flag');
    const textEl = document.getElementById('current-lang-text');
    const optZh = document.getElementById('lang-opt-zh');
    const optEn = document.getElementById('lang-opt-en');
    const drop = document.getElementById('lang-dropdown');

    if (currentLang === 'zh') {
        if (flagEl) flagEl.innerText = '🇨🇳';
        if (textEl) textEl.innerText = '简体中文';
        if (optZh) optZh.classList.add('active');
        if (optEn) optEn.classList.remove('active');
    } else {
        if (flagEl) flagEl.innerText = '🇺🇸';
        if (textEl) textEl.innerText = 'English';
        if (optZh) optZh.classList.remove('active');
        if (optEn) optEn.classList.add('active');
    }

    // 更新完成后强制关闭菜单
    if (drop) drop.classList.remove('active');
}

/**
 * 统一时间格式化工具 (显示本地时区)
 */
function formatLocalTime(dateInput) {
    if (!dateInput) return '--';
    
    try {
        let s = String(dateInput).trim();
        // 统一日期时间分隔符
        s = s.replace(/\s+/, 'T');
        
        // 兼容性处理：高精度秒小数截断 (针对 Safari 等浏览器)
        const dotIdx = s.indexOf('.');
        if (dotIdx !== -1) {
            let endOfFraction = s.length;
            const zIdx = s.indexOf('Z');
            const plusIdx = s.indexOf('+');
            if (zIdx !== -1) endOfFraction = zIdx;
            else if (plusIdx !== -1) endOfFraction = plusIdx;
            
            const fractionLen = endOfFraction - dotIdx - 1;
            if (fractionLen > 3) {
                s = s.substring(0, dotIdx + 4) + s.substring(endOfFraction);
            }
        }
        
        // 追加 UTC 标识
        if (!s.includes('Z') && !s.includes('+') && s.length >= 10) {
            s += 'Z';
        }
        
        const d = new Date(s);
        if (isNaN(d.getTime())) {
            // 最后的兜底
            const d2 = new Date(dateInput);
            return isNaN(d2.getTime()) ? dateInput : d2.toLocaleString();
        }
        
        // 格式化输出为本地时区 24 小时制
        const p = (n) => String(n).padStart(2, '0');
        return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
    } catch (e) {
        return dateInput;
    }
}

function showToast(msg, type = 'success') {
    const container = document.getElementById('toast-container');
    const t = document.createElement('div');
    t.className = `toast ${type === 'error' ? 'toast-error' : 'toast-success'}`;
    t.innerHTML = `<span>${msg}</span>`;
    container.appendChild(t);
    setTimeout(() => {
        t.classList.add('toast-exit');
        setTimeout(() => t.remove(), 300);
    }, 3000);
}

// --- Preview Modal Logic ---
async function previewCurrentJob() {
    if(!selectedScenario) return showToast(T('msg_select_scenario'), 'warning');
    
    const data = {};
    document.querySelectorAll('.data-field').forEach(i => data[i.dataset.key] = i.value);
    
    const modal = document.getElementById('preview-modal');
    const img = document.getElementById('modal-preview-img');
    const loader = document.getElementById('preview-loader');
    
    img.classList.add('is-hidden');
    loader.classList.add('is-flex');
    modal.classList.add('is-open');

    try {
        const res = await secureFetch('/api/preview', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({ 
                zpl: selectedScenario.content, 
                variables: data,
                width: 4, height: 6, dpi: 203 
            })
        });
        const blob = await res.blob();
        img.src = URL.createObjectURL(blob);
        img.classList.remove('is-hidden');
        loader.classList.remove('is-flex');
    } catch (e) {
        showToast('预览渲染失败: ' + e.message, 'error');
        closePreviewModal();
    }
}

function closePreviewModal() {
    document.getElementById('preview-modal').classList.remove('is-open');
}

function refreshData(tabId) {
    switch(tabId) {
        case 'scenarios': loadScenarios(); break;
        case 'hardware': loadHardware(); break;
        case 'industry': loadIndustry(); break;
        case 'monitor': 
            loadLogs(1);
            loadHardwareEvents();
            loadAnalysisDashboard();
            break;
        case 'live':
            initLiveMonitor();
            break;
        case 'debug': 
            loadPrintersToDebugSelect();
            loadWebhooks(); 
            break;
        case 'maintenance':
            loadPrintersToMaintSelect();
            loadSystemParams();
            loadMaintenanceCapabilities();
            loadIntegrationStatus();
            break;
        case 'modbus':
            loadModbusTemplates();
            loadModbusMappings();
            loadIoTriggers();
            break;
    }
}

function renderAnalysisList(containerId, items, renderItem) {
    const container = document.getElementById(containerId);
    if (!container) return;
    if (!Array.isArray(items) || items.length === 0) {
        container.innerHTML = '<p class="placeholder-note">暂无数据</p>';
        return;
    }

    container.innerHTML = items.map(renderItem).join('');
}

async function loadAnalysisDashboard() {
    try {
        const [dailyRes, errorRes, perfRes] = await Promise.all([
            secureFetch('/api/analysis/daily?days=7'),
            secureFetch('/api/analysis/errors'),
            secureFetch('/api/analysis/performance')
        ]);

        const [dailyJson, errorJson, perfJson] = await Promise.all([
            readObjectJson(dailyRes),
            readObjectJson(errorRes),
            readObjectJson(perfRes)
        ]);

        renderAnalysisList('analysis-daily-summary', dailyJson.data || [], item => {
            return `<div class="analysis-pill"><strong>${item.date}</strong>总量 ${item.total} / 成功 ${item.success} / 失败 ${item.error}</div>`;
        });

        const topErrors = errorJson.data && Array.isArray(errorJson.data.topErrors) ? errorJson.data.topErrors : [];
        renderAnalysisList('analysis-error-summary', topErrors, item => {
            return `<div class="analysis-pill"><strong>${escapeHtml(item.errorMessage || 'Unknown')}</strong>出现 ${item.count} 次</div>`;
        });

        const perf = perfJson.data && Array.isArray(perfJson.data.avgDurationByJobType) ? perfJson.data.avgDurationByJobType : [];
        renderAnalysisList('analysis-perf-summary', perf, item => {
            return `<div class="analysis-pill"><strong>${escapeHtml(item.jobType || 'Unknown')}</strong>平均 ${Math.round(item.avgDurationMs || 0)} ms</div>`;
        });
    } catch (e) {
        ['analysis-daily-summary', 'analysis-error-summary', 'analysis-perf-summary'].forEach(id => {
            const container = document.getElementById(id);
            if (container) {
                container.innerHTML = `<p class="preview-error">分析摘要加载失败: ${escapeHtml(e.message || '未知错误')}</p>`;
            }
        });
    }
}

async function loadMaintenanceCapabilities() {
    const container = document.getElementById('maint-sentinel-meta');
    if (!container) return;

    try {
        const [capRes, hwidRes] = await Promise.all([
            secureFetch('/api/maintenance/diagnostic/capabilities'),
            secureFetch('/api/maintenance/sentinel/hwid')
        ]);
        const [capJson, hwidJson] = await Promise.all([
            readObjectJson(capRes),
            readObjectJson(hwidRes)
        ]);

        const hwid = hwidJson && hwidJson.success ? (hwidJson.data || '-') : '读取失败';
        const capabilityKeys = capJson && capJson.success && capJson.data ? Object.keys(capJson.data) : [];
        const capabilityText = capabilityKeys.length > 0
            ? capabilityKeys.map(key => `${key}: ${capJson.data[key].supportsSelfTest ? 'SelfTest' : '-'}${capJson.data[key].supportsCalibration ? ' / Calibrate' : ''}`).join('<br>')
            : '无能力数据';

        container.innerHTML = `
            <div class="analysis-pill">
                <strong>Sentinel HWID</strong>
                <div class="text-xxs">${escapeHtml(hwid)}</div>
            </div>
            <div class="analysis-pill">
                <strong>诊断能力</strong>
                <div class="text-xxs">${capabilityText}</div>
            </div>`;
    } catch (e) {
        container.innerHTML = `<p class="preview-error">Sentinel 元数据加载失败: ${escapeHtml(e.message || '未知错误')}</p>`;
    }
}

async function loadIntegrationStatus() {
    const container = document.getElementById('maint-integration-meta');
    if (!container) return;

    try {
        const [telemetryRes, cloudBridgeRes] = await Promise.all([
            secureFetch('/api/maintenance/telemetry/status'),
            secureFetch('/api/maintenance/cloudbridge/status')
        ]);
        const [telemetryJson, cloudBridgeJson] = await Promise.all([
            readObjectJson(telemetryRes),
            readObjectJson(cloudBridgeRes)
        ]);

        const telemetry = telemetryJson && telemetryJson.success ? telemetryJson.data : null;
        const cloudBridge = cloudBridgeJson && cloudBridgeJson.success ? cloudBridgeJson.data : null;

        const telemetryText = telemetry
            ? `Enabled=${telemetry.enabled ? 'true' : 'false'} / Endpoint=${escapeHtml(telemetry.endpoint || '-')}`
            : '不可用';
        const telemetryRecent = telemetry && Array.isArray(telemetry.recent) ? telemetry.recent.slice(0, 3) : [];
        const telemetryRecentHtml = telemetryRecent.length > 0
            ? telemetryRecent.map(item => `<div class="text-xxs">${escapeHtml(item.eventType)} - ${escapeHtml(item.status)}</div>`).join('')
            : '<div class="text-xxs">暂无最近记录</div>';

        const bridgeText = cloudBridge
            ? `Enabled=${cloudBridge.enabled ? 'true' : 'false'} / Agent=${escapeHtml(cloudBridge.agentId || cloudBridge.agentID || cloudBridge.agentid || '-')}`
            : '不可用';
        const bridgeMeta = cloudBridge
            ? `<div class="text-xxs">Polls=${cloudBridge.pollCount || 0} / Accepted=${cloudBridge.acceptedJobs || 0} / Duplicates=${cloudBridge.duplicateJobs || 0}</div>`
            : '<div class="text-xxs">暂无状态</div>';

        container.innerHTML = `
            <div class="analysis-pill">
                <strong>Telemetry</strong>
                <div class="text-xxs">${telemetryText}</div>
                ${telemetryRecentHtml}
            </div>
            <div class="analysis-pill">
                <strong>CloudBridge</strong>
                <div class="text-xxs">${bridgeText}</div>
                ${bridgeMeta}
            </div>`;
    } catch (e) {
        container.innerHTML = `<p class="preview-error">集成状态加载失败: ${escapeHtml(e.message || '未知错误')}</p>`;
    }
}

// --- Modbus Integration (Template-Centric) ---
async function loadModbusTemplates() {
    const res = await secureFetch('/api/template');
    const json = await readObjectJson(res);
    const sel = document.getElementById('mb-template-select');
    const ioSel = document.getElementById('io-tpl-select');
    if(!sel || !json.success) return;
    
    const options = '<option value="">-- 请选择映射模板 --</option>' + 
        json.data.map(t => `<option value="${t.name}">${t.name}</option>`).join('');
    
    sel.innerHTML = options;
    if(ioSel) ioSel.innerHTML = options;
}

// --- Automation: IO Trigger (Zero-Code Master Mode) ---
async function loadIoTriggers() {
    try {
        const res = await secureFetch('/api/iotrigger');
        if (!res.ok) return;
        const json = await readObjectJson(res);
        const body = document.querySelector('#io-trigger-table tbody');
        if (!body || !json.success) return;

        body.innerHTML = '';
        json.data.forEach(c => {
            const lastTime = c.lastTriggerTime ? formatLocalTime(c.lastTriggerTime) : '从未触发';
            const signalText = c.lastSignalValue === null || c.lastSignalValue === undefined ? '-' : String(c.lastSignalValue);
            const resultText = c.lastResult || 'Idle';
            const errorText = c.lastError ? `<div class="text-error text-xxs">${c.lastError}</div>` : '';
            body.innerHTML += `<tr>
                <td><b>${c.name}</b></td>
                <td><code>${c.remoteIp}</code></td>
                <td>${c.ioType}: ${c.address}</td>
                <td><span class="badge badge-success">${c.templateName}</span></td>
                <td class="text-xxs">上次触发: ${lastTime}<br>最近信号: ${signalText}<br>${resultText}${errorText}</td>
                <td>
                    <button data-action="delete-io-trigger" data-id="${c.id}" class="btn btn-outline btn-xs btn-outline-danger">删除</button>
                </td>
            </tr>`;
        });
    } catch (e) { console.error('Failed to load triggers:', e); }
}

async function addIoTrigger() {
    const name = document.getElementById('io-name').value;
    const ip = document.getElementById('io-ip').value;
    const addr = document.getElementById('io-addr').value;
    const tpl = document.getElementById('io-tpl-select').value;
    
    if(!name || !ip || !tpl) return showToast(T('msg_fill_form'), 'warning');

    try {
        const res = await secureFetch('/api/iotrigger', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({
                name, remoteIp: ip, remotePort: 502,
                address: parseInt(addr), ioType: 'DI',
                templateName: tpl, isEnabled: true
            })
        });

        if (res.ok) {
            showToast(T('msg_edge_ready'));
            document.getElementById('io-name').value = '';
            loadIoTriggers();
        } else {
            showToast(T('msg_save_fail', await res.text()), 'error');
        }
    } catch (e) { showToast(T('msg_comm_error', e.message), 'error'); }
}

async function deleteIoTrigger(id) {
    if(!confirm(T('msg_confirm_delete'))) return;
    await secureFetch('/api/iotrigger/' + id, { method: 'DELETE' });
    loadIoTriggers();
}

async function onModbusTemplateChange() {
    const name = document.getElementById('mb-template-select').value;
    const area = document.getElementById('mb-mapping-area');
    if(!name) {
        area.innerHTML = `<p class="placeholder-note-lg">${T('msg_select_mb_tpl')}</p>`;
        return;
    }

    // Find template to extract variables
    const t = currentTemplates.find(x => x.name === name);
    if(!t) return;

    const regex = /\{\{([^\}]+)\}\}|\$\{([^\}]+)\}|\[\[([^\]]+)\]\]/g;
    let match;
    const keys = new Set();
    while ((match = regex.exec(t.content)) !== null) {
        keys.add(match[1] || match[2] || match[3]);
    }
    const keyList = Array.from(keys);

    if (keyList.length === 0) {
        area.innerHTML = `<p class="placeholder-note">${T('msg_no_params')}</p>`;
        return;
    }

    area.innerHTML = `
        <div class="mb-map-header">
            <span>${T('label_var_name')}</span><span>${T('label_reg_addr')}</span><span>${T('label_length')}</span><span>${T('label_action')}</span>
        </div>
    `;

    keyList.forEach(k => {
        area.innerHTML += `
            <div class="row mb-map-row">
                <div class="col-4"><b>{{${k}}}</b></div>
                <div class="col-3"><input type="number" id="mb-reg-${k}" placeholder="40001" class="text-sm"></div>
                <div class="col-2"><input type="number" id="mb-len-${k}" value="10" class="text-sm"></div>
                <div class="col-3"><button data-action="add-modbus-mapping" data-template-name="${name}" data-variable-name="${k}" class="btn btn-primary w-100 p-sm btn-tiny">保存綁點</button></div>
            </div>
        `;
    });
}

async function loadModbusMappings() {
    const res = await secureFetch('/api/modbusconfig/mappings');
    const data = await readArrayJson(res);
    const body = document.querySelector('#modbus-mapping-table tbody');
    if (!body) return;
    body.innerHTML = '';
    data.forEach(m => {
        body.innerHTML += `<tr>
            <td><span class="badge badge-info">${m.templateName || 'Global'}</span></td>
            <td><b>{{${m.variableName}}}</b></td>
            <td><code class="text-accent">${m.registerAddress}</code></td>
            <td>${m.length} Regs</td>
            <td>
                <button data-action="delete-modbus-mapping" data-template-name="${m.templateName || ''}" data-variable-name="${m.variableName}" class="btn btn-outline btn-xs btn-outline-danger">移除</button>
            </td>
        </tr>`;
    });
}

async function addModbusMapping(templateName, variableName) {
    const reg = document.getElementById('mb-reg-' + variableName).value;
    const len = document.getElementById('mb-len-' + variableName).value;
    
    if(!reg) return showToast('请填入寄存器号', 'warning');
    
    const res = await secureFetch('/api/modbusconfig/mappings', {
        method: 'POST',
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify({
            templateName: templateName,
            registerAddress: parseInt(reg),
            variableName: variableName,
            length: parseInt(len),
            isEnabled: true,
            dataType: 'ASCII'
        })
    });
    
    const json = await readObjectJson(res);
    if (res.ok && json.success) {
        showToast(`✅ [${templateName}] 变量 ${variableName} 映射成功`);
        loadModbusMappings();
    } else {
        showToast('映射失败: ' + (json.message || '未知冲突'), 'error');
    }
}

async function deleteModbusMapping(templateName, variableName) {
    if(!confirm('确定要删除该映射吗？')) return;
    const encodedTemplateName = encodeURIComponent(templateName || '');
    const encodedVariableName = encodeURIComponent(variableName || '');
    await secureFetch(`/api/modbusconfig/mappings/${encodedTemplateName}/${encodedVariableName}`, { method: 'DELETE' });
    loadModbusMappings();
}

async function loadWebhooks() {
    const res = await secureFetch('/api/config/webhooks');
    const json = await readObjectJson(res);
    const list = document.getElementById('webhook-list');
    if(!list || !json.success) return;
    list.innerHTML = '';
    const data = json.data || [];
    data.forEach(w => {
        list.innerHTML += `<div class="card webhook-item">
            <span>[${w.eventType}] ${w.url}</span>
            <button data-action="delete-webhook" data-id="${w.id}" class="btn-link-danger">移除</button>
        </div>`;
    });
}

async function saveWebhook() {
    const url = document.getElementById('hook-url').value;
    const event = document.getElementById('hook-event').value;
    if(!url) return showToast('请输入 URL', 'warning');
    await secureFetch('/api/config/webhooks', {
        method: 'POST',
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify({ url, eventType: event, isEnabled: true })
    });
    document.getElementById('hook-url').value = '';
    loadWebhooks();
}

async function deleteWebhook(id) {
    await secureFetch('/api/config/webhooks/' + id, { method: 'DELETE' });
    loadWebhooks();
}

async function runDiscovery() {
    const btn = document.getElementById('btn-discover');
    const container = document.getElementById('discovery-results');
    btn.disabled = true;
    btn.innerText = '正在全网扫描中 (约需 10-15 秒)...';
    container.innerHTML = '<p class="text-accent">正在嗅探局域网 TCP/9100 端口及本地物理端口...</p>';
    
    try {
        const res = await secureFetch('/api/maintenance/discover');
        const json = await readObjectJson(res);
        btn.disabled = false;
        btn.innerText = '🔍 再次扫描设备';
        
        if (!json.success || !json.data || !json.data.length) {
            container.innerHTML = '<p class="text-error">未能嗅探到设备或接口异常。请检查网络连通性。</p>';
            return;
        }

        const devices = json.data;
        container.innerHTML = '<p>嗅探到以下资产，点击可快速填入注册表：</p>';
        devices.forEach(d => {
            const div = document.createElement('div');
            div.className = 'card discovery-item';
            const protocol = d.protocol || 'ZPL';
            div.innerHTML = `<b>${d.name}</b> <br> <span class="text-accent">${d.address}</span> [${d.type.toUpperCase()} / ${protocol}]`;
            div.onclick = () => {
                showTab('hardware');
                document.getElementById('prn-name').value = d.name;
                document.getElementById('prn-address').value = d.address;
                document.getElementById('prn-type').value = d.type;
                document.getElementById('prn-protocol').value = protocol;
                showToast(`已填充发现结果: ${d.name} / ${protocol}`);
                window.scrollTo({ top: 300, behavior: 'smooth' });
            };
            container.appendChild(div);
        });
    } catch (e) {
        btn.disabled = false;
        btn.innerText = '🔍 扫描失败，重试';
        container.innerHTML = '<p class="text-error">扫描异常: ' + e.message + '</p>';
    }
}

async function loadPrintersToDebugSelect() {
    const pRes = await secureFetch('/api/config/printers');
    const json = await readObjectJson(pRes);
    const sel = document.getElementById('debug-pdf-printer-select');
    if (!sel || !json.success) return;
    sel.innerHTML = '<option value="">-- 选择目标打印机 --</option>';
    const prns = json.data || [];
    prns.forEach(p => {
        sel.innerHTML += `<option value="${p.id}">${p.name} (${p.address})</option>`;
    });
}

function populatePrinterSelect(selectId, options = {}) {
    const sel = document.getElementById(selectId);
    if (!sel) return;

    const includeAuto = !!options.includeAuto;
    const autoLabel = options.autoLabel || '-- 系统自动择优 (Auto Route) --';
    const emptyLabel = options.emptyLabel || '-- 选择目标打印机 --';

    sel.innerHTML = includeAuto
        ? `<option value="">${autoLabel}</option>`
        : `<option value="">${emptyLabel}</option>`;

    if (includeAuto) {
        const groups = [...new Set(printerConfigs.filter(p => p.groupName).map(p => p.groupName))];
        groups.forEach(g => {
            sel.innerHTML += `<option value="${g}">集群队列: [${g}] (支持故障转移)</option>`;
        });
    }

    printerConfigs.forEach(p => {
        sel.innerHTML += `<option value="${p.id}">${p.name} (${p.address})</option>`;
    });
}

// --- Scenarios (Business Jobs) ---
async function loadScenarios() {
    try {
        const res = await apiFetch('/api/template');
        const json = await readObjectJson(res);
        if (!json.success) return;
        currentTemplates = json.data || [];
        const list = document.getElementById('scenario-list');
        list.innerHTML = '';
        currentTemplates.forEach(t => {
            const div = document.createElement('div');
            div.className = 'card scenario-card' + (selectedScenario && selectedScenario.id === t.id ? ' selected' : '');
            div.id = 'scene-' + t.id;
            div.innerHTML = `<h3>${t.name}</h3><p class="text-dim-sm">${t.description || '工业标准模板'}</p>`;
            div.onclick = () => selectScenario(t);
            list.appendChild(div);
        });

        // Load printers for the dropdown
        await loadPrintersToSelect();
    } catch (e) {
        console.error('Failed to load scenarios', e);
    }
}

async function loadPrintersToSelect() {
    const pRes = await secureFetch('/api/config/printers');
    const json = await readObjectJson(pRes);
    if (!json.success) return;
    printerConfigs = json.data || [];
    populatePrinterSelect('smart-printer-select', { includeAuto: true });
    populatePrinterSelect('designer-printer-select');
}

function selectScenario(t) {
    selectedScenario = t;
    document.querySelectorAll('.scenario-card').forEach(c => c.classList.remove('selected'));
    const card = document.getElementById('scene-' + t.id);
    if (card) card.classList.add('selected');
    
    const info = document.getElementById('job-info');
    if (info) info.innerText = '当前方案: ' + t.name;
    
    const form = document.getElementById('dynamic-form');
    if (!form) return;
    
    form.innerHTML = '';
    // Parse variables: {{VAR}} or ${VAR} or [VAR]
    const regex = /\{\{([^\}]+)\}\}|\$\{([^\}]+)\}|\[\[([^\]]+)\]\]/g;
    let match;
    const keys = new Set();
    while ((match = regex.exec(t.content)) !== null) {
        keys.add(match[1] || match[2] || match[3]);
    }
    const keyList = Array.from(keys);
    if(keyList.length === 0) {
        form.innerHTML = '<p class="col-12 placeholder-note">该场景无需外部输入参数</p>';
    } else {
        keyList.forEach(k => {
            const isAuto = k.startsWith('AUTO_SN:');
            const div = document.createElement('div');
            div.className = 'col-6';
            div.innerHTML = `<label class="form-var-label">${k}${isAuto ? ' <span class="badge badge-info badge-micro">自动生成</span>' : ''}</label>
                             <input type="text" class="data-field" data-key="${k}" 
                                    ${isAuto ? 'value="[AUTO]" disabled class="input-disabled"' : ''} 
                                    placeholder="请输入 ${k}...">`;
            form.appendChild(div);
        });
    }
}

async function executeSmartPrint() {
    if(!selectedScenario) return showToast('🚨 请先在左侧选择作业场景', 'warning');
    
    const data = {};
    document.querySelectorAll('.data-field').forEach(i => data[i.dataset.key] = i.value);
    const target = document.getElementById('smart-printer-select').value;
    
    try {
        const res = await sdk.smartPrint(selectedScenario.name, data, target || null);
        if(res.success && res.data && res.data.jobId) {
            showToast(`✅ 任务 ${res.data.jobId.substring(0,8)} 已下派`);
        } else {
            const suffix = res && res.errorCode ? ` [${res.errorCode}]` : '';
            showToast('❌ 调度异常: ' + ((res && res.message) || '未知错误') + suffix, 'error');
        }
    } catch (e) {
        showToast('❌ 通信失败: ' + e.message, 'error');
    }
}

async function simulateLoad() {
    if(!currentTemplates.length) return showToast('🚨 数据未加载，请刷新页面', 'warning');
    
    const count = 5;
    showToast(`🚀 压力测试模式: 将模拟并发下发 ${count} 个混合作业，请实时观察“连接矩阵”。`);
    
    const tasks = [];
    for(let i=0; i<count; i++) {
        const t = currentTemplates[i % currentTemplates.length];
        const dummyData = { "MaterialName": "STRESS_LOAD_" + i, "Quantity": i, "LotNo": "BATCH_" + Date.now() };
        tasks.push(sdk.smartPrint(t.name, dummyData));
    }
    
    await Promise.all(tasks);
    showTab('monitor');
}

function renderDiagnosticCard(diag, statusEl, finger) {
    statusEl.innerText = T('msg_diag_ready');
    let html = `<div class="diag-card">`;
    for (let key in diag) {
        html += `<div class="diag-item"><b>${key}:</b><br><pre class="diag-pre">${diag[key]}</pre></div>`;
    }
    html += `</div>`;
    finger.innerHTML = html;
}

// --- Hardware Management ---
async function loadHardware() {
    const res = await apiFetch('/api/config/printers');
    const json = await readObjectJson(res);
    if (!json.success) return showToast('获取资产失败: ' + json.message, 'error');
    
    const data = json.data || [];
    printerConfigs = data;
    
    const body = document.querySelector('#printer-registry-table tbody');
    if (body) {
        body.innerHTML = '';
        if (Array.isArray(data)) {
            data.forEach(p => {
                body.innerHTML += `<tr id="printer-row-${p.id}">
                    <td><b>${p.name}</b></td>
                    <td><span class="badge ${p.groupName ? 'badge-info' : 'badge-warning'}">${p.groupName || '独立节点'}</span></td>
                    <td><code class="text-accent">${p.address}</code> (${p.type.toUpperCase()})</td>
                    <td class="status-cell"><span class="badge badge-info">检测中...</span></td>
                    <td>
                        <div class="table-actions">
                            <button data-action="test-print-by-id" data-printer-id="${p.id}" class="btn btn-outline btn-xs">测试</button>
                            <button data-action="run-diagnostics-by-id" data-printer-id="${p.id}" class="btn btn-outline btn-xs btn-outline-warning">诊断</button>
                            <button data-action="delete-printer-by-id" data-printer-id="${p.id}" class="btn btn-outline btn-xs btn-outline-danger">移除</button>
                        </div>
                    </td>
                </tr>`;
            });
        }
    }

    const prnStat = document.getElementById('stat-printers');
    if (prnStat) prnStat.innerText = data.length;
    
    const grpStat = document.getElementById('stat-groups');
    if (grpStat) {
        const groups = new Set(data.filter(p => p.groupName).map(p => p.groupName)).size;
        grpStat.innerText = groups;
    }

    // Real-time Pool
    const pResponse = await secureFetch('/api/monitoring/pool');
    const pJson = await readObjectJson(pResponse);
    const poolView = document.getElementById('connection-pool-view');
    if (poolView && pJson.success) {
        const pool = pJson.data || [];
        poolView.innerHTML = pool.length ? '' : '<p class="placeholder-note">当前无活跃长连接任务</p>';
        let activeCount = 0;
        pool.forEach(p => {
            if(p.isOpen) activeCount++;
            const prn = data.find(d => d.address === p.address);
            poolView.innerHTML += `<div class="card col-12 pool-card ${p.isOpen ? 'pool-open' : 'pool-warn'}">
                <div class="pool-main">
                    <b class="pool-name">${prn ? prn.name : '未识别终端'}</b><br>
                    <code class="pool-address">${p.address}</code>
                </div>
                <div class="pool-side">
                    <span class="badge ${p.isOpen ? 'badge-success' : 'badge-warning'} pool-badge">${p.isOpen ? 'CONNECTED' : 'POOLED'}</span><br>
                    <small class="pool-last-used">最后占用: ${formatLocalTime(p.lastUsed)}</small>
                </div>
            </div>`;
        });
        const activeEl = document.getElementById('stat-active');
        if (activeEl) activeEl.innerText = activeCount;
    }

    // NEW: Load Printer Statuses
    await refreshPrinterStatuses();
}

async function refreshPrinterStatuses() {
    try {
        const res = await apiFetch('/api/monitoring/printers-status');
        const json = await readObjectJson(res);
        if (!json.success || !Array.isArray(json.data)) return;
        
        const statuses = json.data;
        statuses.forEach(async (s) => {
            const row = document.querySelector(`#printer-row-${s.id} .status-cell`);
            if (row) {
                let badgeClass = 'badge-success';
                let text = '就绪 (Ready)';
                let eventType = 'READY';

                if (s.isOffline) { 
                    badgeClass = 'badge-error'; text = '离线 (Offline)'; 
                    eventType = 'OFFLINE';
                }
                else if (s.status.includes('PaperOut')) { 
                    badgeClass = 'badge-error'; text = '缺纸 (Paper Out)'; 
                    eventType = 'PAPER_OUT';
                }
                else if (s.status.includes('RibbonOut')) { 
                    badgeClass = 'badge-error'; text = '碳带用尽 (Ribbon Out)'; 
                    eventType = 'RIBBON_OUT';
                }
                else if (s.status.includes('Paused')) { 
                    badgeClass = 'badge-warning'; text = '暂停 (Paused)'; 
                    eventType = 'PAUSED';
                }
                else if (s.status.includes('HeadOpen')) { 
                    badgeClass = 'badge-error'; text = '打印头开启'; 
                    eventType = 'HEAD_OPEN';
                }
                
                row.innerHTML = `<span class="badge ${badgeClass}">${text}</span>`;

                // Logic: If status changed and it's not a healthy state, log it.
                if (lastStatuses[s.id] !== eventType) {
                    if (eventType !== 'READY') {
                        console.log(`[Health Alert] ${s.address} state changed: ${lastStatuses[s.id]} -> ${eventType}`);
                        recordHardwareEvent(s.id, s.address, eventType, text);
                    }
                    lastStatuses[s.id] = eventType;
                }
            }
        });
    } catch (e) {
        console.warn('Status refresh skipped: ' + e.message);
    }
}

async function runDiagnostics(id, name, address, type, protocol) {
    console.log(`[Diagnostic] Starting for ${name} at ${address}...`, {id, type, protocol});
    showToast(`正在对 [${name}] 发起深度诊断...`);
    const statusEl = document.getElementById('deep-diag-status');
    const finger = document.getElementById('maint-fingerprint');
    const maintSelect = document.getElementById('maint-printer-select');
    if (maintSelect) maintSelect.value = id;
    if (statusEl) statusEl.innerText = T('msg_diagnosing');
    try {
        const res = await apiFetch('/api/maintenance/diagnostics', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({ printerId: id, printerName: name, address, type, protocol })
        });
        const json = await readObjectJson(res);
        if(json.success && json.data) {
            const diag = json.data;
            if (statusEl && finger) {
                renderDiagnosticCard(diag, statusEl, finger);
            }
            showTab('maintenance');
            showToast(`诊断完成: ${diag.Printer_Model || '未知设备'} / ${diag.Status || '就绪'}`);
        } else {
            if (statusEl) statusEl.innerText = T('msg_exec_fail', json.message || '未知错误');
            showToast('诊断过程失败: ' + (json.message || '未知错误'), 'error');
        }
    } catch (e) {
        if (statusEl) statusEl.innerText = T('msg_exec_fail', e.message);
        showToast('诊断异常: ' + e.message, 'error');
    }
}

async function savePrinter() {
    const nameEl = document.getElementById('prn-name');
    const addrEl = document.getElementById('prn-address');
    const typeEl = document.getElementById('prn-type');
    const groupEl = document.getElementById('prn-group');
    const priEl = document.getElementById('prn-priority');
    const protoEl = document.getElementById('prn-protocol');

    if (!nameEl || !addrEl) return;

    const p = { 
        name: nameEl.value, 
        address: addrEl.value, 
        type: typeEl.value,
        groupName: groupEl.value,
        priority: parseInt(priEl?.value || 0),
        protocol: protoEl?.value || 'ZPL'
    };
    if(!p.name || !p.address) return showToast('请填入名称和地址', 'warning');
    
    const res = await apiFetch('/api/config/printers', { 
        method:'POST', 
        headers:{'Content-Type':'application/json'}, 
        body:JSON.stringify(p)
    });
    const json = await readObjectJson(res);

    if (json.success) {
        showToast('配置同步成功');
        // Clear form
        document.getElementById('prn-name').value = '';
        document.getElementById('prn-address').value = '';
        loadHardware();
    } else {
        showToast('同步失败: ' + json.message, 'error');
    }
}

async function deletePrinter(id) {
    if(!confirm('确定要移除该资产吗？')) return;
    await secureFetch('/api/config/printers/' + id, { method:'DELETE' });
    loadHardware();
}

// --- Designer ---
function escapeHtml(value) {
    return String(value || '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

function tryParseAtomLayout(content) {
    const raw = (content || '').trim();
    if (!raw || !raw.startsWith('{')) {
        return null;
    }

    try {
        const parsed = JSON.parse(raw);
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
            return null;
        }

        if (!Array.isArray(parsed.elements) || typeof parsed.width !== 'number' || typeof parsed.height !== 'number') {
            return null;
        }

        return parsed;
    } catch {
        return null;
    }
}

function renderLayoutAdvice(previewArea, result) {
    const payload = result && result.data && typeof result.data === 'object' ? result.data : null;
    const advice = payload && payload.advice && typeof payload.advice === 'object' ? payload.advice : null;
    const recommendations = payload && Array.isArray(payload.recommendations) ? payload.recommendations : [];
    const title = escapeHtml(result && result.message ? result.message : '布局校验失败');

    let meta = '';
    if (advice) {
        const metaParts = [];
        if (typeof advice.elementIndex === 'number') metaParts.push(`元素 #${advice.elementIndex}`);
        if (advice.elementType) metaParts.push(`类型 ${escapeHtml(advice.elementType)}`);
        if (advice.targetDpi) metaParts.push(`DPI ${advice.targetDpi}`);
        if (advice.currentModulePx || advice.requiredModulePx) metaParts.push(`模块 ${advice.currentModulePx}px -> ${advice.requiredModulePx}px`);
        meta = metaParts.length ? `<p class="preview-error-meta">${metaParts.join(' | ')}</p>` : '';
    }

    const adviceHtml = recommendations.length
        ? `<div class="preview-advice-list">${recommendations.map(item => `<div class="preview-advice-item">${escapeHtml(item)}</div>`).join('')}</div>`
        : '';

    previewArea.innerHTML = `
        <div class="preview-error-card">
            <p class="preview-error-title">${title}</p>
            ${meta}
            ${adviceHtml}
        </div>`;
}

function getDesignerPrinterConfig() {
    const sel = document.getElementById('designer-printer-select');
    const value = sel ? sel.value : '';
    if (!value) {
        return null;
    }

    return printerConfigs.find(p => p.id === value) || null;
}

async function previewTemplate() {
    const content = document.getElementById('tpl-content').value;
    const previewArea = document.getElementById('designer-preview');
    previewArea.innerHTML = '<p class="preview-status">正在通过云端引擎渲染预览...</p>';

    try {
        const maybeLayout = tryParseAtomLayout(content);
        if (maybeLayout) {
            const validate = await sdk.validateLayout(maybeLayout, { dpi: maybeLayout.dpi || 203 });
            if (!validate || validate.success === false) {
                renderLayoutAdvice(previewArea, validate || { message: '布局校验失败' });
                return;
            }

            const preview = await sdk.previewLayout(maybeLayout, { dpi: maybeLayout.dpi || 203 });
            if (!preview || preview.success === false || !preview.data) {
                renderLayoutAdvice(previewArea, preview || { message: '布局预览失败' });
                return;
            }

            const url = URL.createObjectURL(preview.data);
            previewArea.innerHTML = `<img src="${url}" alt="Layout Preview">`;
            return;
        }

        const res = await secureFetch('/api/preview', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({ zpl: content, width: 4, height: 6, dpi: 203 })
        });
        const blob = await res.blob();
        const url = URL.createObjectURL(blob);
        previewArea.innerHTML = `<img src="${url}" alt="ZPL Preview">`;
    } catch (e) {
        previewArea.innerHTML = '<p class="preview-error">渲染预览失败: ' + e.message + '</p>';
    }
}

async function validateTemplate() {
    const content = document.getElementById('tpl-content').value;
    const previewArea = document.getElementById('designer-preview');
    const maybeLayout = tryParseAtomLayout(content);
    if (!maybeLayout) {
        previewArea.innerHTML = '<p class="preview-status">当前内容不是 AtomLayout JSON，布局校验已跳过。可继续使用 ZPL 预览或直接打印。</p>';
        return;
    }

    previewArea.innerHTML = '<p class="preview-status">正在执行布局校验...</p>';
    const result = await sdk.validateLayout(maybeLayout, { dpi: maybeLayout.dpi || 203 });
    if (!result || result.success === false) {
        renderLayoutAdvice(previewArea, result || { message: '布局校验失败' });
        return;
    }

    previewArea.innerHTML = `
        <div class="preview-error-card">
            <p class="preview-error-title">布局校验通过</p>
            <p class="preview-error-meta">输出尺寸 ${result.data.outputWidthPx}x${result.data.outputHeightPx}px @ ${result.data.targetDpi} DPI</p>
        </div>`;
}

async function printTemplateToDevice() {
    const content = document.getElementById('tpl-content').value;
    const printer = getDesignerPrinterConfig();
    if (!printer) {
        showToast('请先选择目标打印机', 'warning');
        return;
    }

    try {
        const maybeLayout = tryParseAtomLayout(content);
        let result;
        if (maybeLayout) {
            result = await sdk.printLayout(printer.address, maybeLayout, {
                type: printer.type || 'tcp',
                protocol: printer.protocol || 'ZPL',
                dpi: maybeLayout.dpi || 203
            });
        } else {
            result = await sdk.printTemplate(
                printer.address,
                content,
                {},
                printer.type || 'tcp',
                printer.protocol || 'ZPL'
            );
        }

        if (result && result.success) {
            showToast('模板已发送到目标打印机');
            return;
        }

        if (maybeLayout) {
            renderLayoutAdvice(document.getElementById('designer-preview'), result || { message: '布局打印失败' });
        }
        showToast('打印失败: ' + ((result && result.message) || '未知错误'), 'error');
    } catch (e) {
        showToast('打印异常: ' + e.message, 'error');
    }
}

async function saveTemplate() {
    const t = {
        name: document.getElementById('tpl-name').value,
        content: document.getElementById('tpl-content').value,
        description: 'User Defined Template',
        protocol: 'ZPL'
    };
    if(!t.name || !t.content) return showToast('请输入模板名称和内容', 'warning');
    
    const res = await apiFetch('/api/template', {
        method: 'POST',
        headers: {'Content-Type': 'application/json'},
        body: JSON.stringify(t)
    });
    const json = await readObjectJson(res);
    if(json.success) {
        showToast('✅ 协议模板已入库');
        loadScenarios();
    } else {
        showToast('❌ 保存失败: ' + json.message, 'error');
    }
}

// --- Industry Features ---
async function loadIndustry() {
    const view = document.getElementById('counter-view');
    view.innerHTML = '<p class="text-dim">持久化序号统计读取中...</p>';
    
    // This endpoint should be implemented in MonitoringController if needed, 
    // for now we show a placeholder that explains the logic.
    setTimeout(() => {
        view.innerHTML = `
            <div class="grid-industry">
                <div class="card card-left-accent">
                    <b>Prod_SN</b> (成品序列号) <br>
                    <span class="industry-code">SN-2026-0042</span>
                    <div class="industry-note">重置模式: Daily | 最后重置: 今日 08:00</div>
                </div>
                <div class="card card-left-warning">
                    <b>Box_ID</b> (外箱标号) <br>
                    <span class="industry-code">B10023</span>
                    <div class="industry-note">重置模式: Never | 历史最高值: 10023</div>
                </div>
            </div>`;
    }, 500);
}

// --- Logs ---
let currentLogPage = 1;
async function loadLogs(page = 1) {
    currentLogPage = page;
    const template = document.getElementById('log-filter-template')?.value || '';
    const printer = document.getElementById('log-filter-printer')?.value || '';
    const status = document.getElementById('log-filter-status')?.value || '';
    const keyword = document.getElementById('log-filter-keyword')?.value || '';

    const url = `/api/monitoring/logs?page=${page}&template=${template}&printer=${printer}&status=${status}&keyword=${keyword}`;
    
    try {
        const res = await secureFetch(url);
        const json = await readObjectJson(res);
        const body = document.querySelector('#audit-table tbody');
        if (!body) return;
        
        body.innerHTML = '';
        if (!json.success || !json.data || !json.data.items) {
             body.innerHTML = `<tr><td colspan="5" class="log-error-cell">⚠️ 无法读取生产日志 (后端返回异常)<br><small>${json.message || '未知架构错误'}</small></td></tr>`;
             return;
        }

        const paged = json.data;
        paged.items.forEach(l => {
            const timeStr = formatLocalTime(l.startTime);
            body.innerHTML += `<tr>
                <td>${timeStr}</td>
                <td><b>${l.templateName || 'RAW'}</b><br><small class="muted-id">ID: ${l.id}</small></td>
                <td>${l.printerName || '--'}<br><small class="text-dim">${l.printerAddress || ''}</small></td>
                <td><span class="badge ${l.status==='Success'?'badge-success':(l.status==='Error'?'badge-error':'badge-info')}">${l.status}</span></td>
                <td class="log-detail-cell">
                    <div title="${l.payload}">DATA: ${l.payload ? l.payload.substring(0, 30) + '...' : '-'}</div>
                    <div class="log-sub-detail">${l.message || ''}</div>
                </td>
            </tr>`;
        });

        // Update Pagination
        const totalPages = Math.ceil(paged.total / paged.pageSize);
        document.getElementById('log-pagination-info').innerText = `第 ${paged.page} 页，共 ${totalPages} 页 (${paged.total} 条记录)`;
        
        // 渲染增强分页页码
        const pageContainer = document.getElementById('log-page-numbers');
        if (pageContainer) {
            pageContainer.innerHTML = '';
            let start = Math.max(1, paged.page - 2);
            let end = Math.min(totalPages, start + 4);
            if (end - start < 4) start = Math.max(1, end - 4);
            
            for (let i = start; i <= end; i++) {
                const btn = document.createElement('button');
                btn.className = `btn btn-page-num ${i === paged.page ? 'btn-primary' : 'btn-outline'}`;
                btn.innerText = i;
                btn.onclick = () => loadLogs(i);
                pageContainer.appendChild(btn);
            }
        }

        document.getElementById('log-prev-btn').disabled = paged.page <= 1;
        document.getElementById('log-next-btn').disabled = paged.page >= totalPages;
    } catch (e) {
        showToast('日志加载失败: ' + e.message, 'error');
    }
}

function changeLogPage(delta) {
    loadLogs(currentLogPage + delta);
}

// --- Hardware Events ---
async function loadHardwareEvents() {
    try {
        const res = await secureFetch('/api/maintenance/events');
        const json = await readObjectJson(res);
        const body = document.querySelector('#hardware-event-table tbody');
        if (!body) return;

        body.innerHTML = '';
        if (!json.success || !Array.isArray(json.data)) return;
        
        const events = json.data;
        events.forEach(e => {
            const timeStr = formatLocalTime(e.timestamp);
            let badgeClass = 'badge-info';
            if (e.eventType === 'PAPER_OUT' || e.eventType === 'RIBBON_OUT' || e.eventType === 'OFFLINE' || e.eventType === 'HEAD_OPEN') badgeClass = 'badge-error';
            if (e.eventType === 'PAUSED') badgeClass = 'badge-warning';
            if (e.eventType === 'DIAGNOSTIC') badgeClass = 'badge-info';

            body.innerHTML += `<tr>
                <td>${timeStr}</td>
                <td>${e.printerName || 'Unknown'}<br><small class="text-dim">ID: ${e.printerId}</small></td>
                <td><span class="badge ${badgeClass}">${e.eventType}</span></td>
                <td>${e.status}</td>
                <td class="log-detail-cell">
                    ${e.details ? (e.details.length > 50 ? e.details.substring(0, 50) + '...' : e.details) : '--'}
                </td>
            </tr>`;
        });
    } catch (e) {
        console.warn('Events load failed: ' + e.message);
    }
}

async function recordHardwareEvent(id, name, type, status) {
    // 优雅处理：背景自动上报仅限 Admin 权限，防止 Visitor 模式下产生大量权限报错
    if (authStatus.role !== 'Admin') {
        console.debug(`[Auth] Skip background event recording for ${name} (Role: ${authStatus.role})`);
        return; 
    }

    try {
        await apiFetch('/api/maintenance/log-event', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({
                printerId: id.toString(),
                printerName: name,
                eventType: type,
                status: status,
                details: `Auto-detected via background health check.`
            })
        });
    } catch (e) {
        console.warn('Failed to record event: ' + e.message);
    }
}

// --- Debug & Maintenance ---
async function testPrint(name, address, type, protocol = 'ZPL') {
    try {
        const res = await apiFetch('/api/maintenance/test-print', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({ targetName: name, address, type, protocol })
        });
        const json = await readObjectJson(res);
        if(res.ok && json.success) showToast('✅ 测试指令已发送至 ' + name);
        else showToast('❌ 测试发送失败: ' + ((json && json.message) || '未知错误'), 'error');
    } catch (e) {
        showToast('❌ 通信错误: ' + e.message, 'error');
    }
}

async function printPdfFile() {
    const fileInput = document.getElementById('debug-pdf-input');
    const target = document.getElementById('debug-pdf-printer-select').value;
    
    if(!fileInput.files.length) return showToast('请先选择一个 PDF 文件', 'warning');
    if(!target) return showToast('请先选择目标打印机地址', 'warning');

    const file = fileInput.files[0];
    const reader = new FileReader();
    reader.onload = async (e) => {
        const base64 = e.target.result.split(',')[1];
        const prn = printerConfigs.find(p => p.id === target || p.groupName === target || p.address === target);
        
        const payload = {
            base64Pdf: base64,
            dpi: 203,
            address: prn ? prn.address : target,
            type: prn ? prn.type : 'tcp',
            protocol: 'ZPL'
        };

        try {
            const res = await secureFetch('/api/print/pdf', {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify(payload)
            });
            const data = await readObjectJson(res);
            if(res.ok) showToast('✅ PDF 任务已下派');
            else showToast('❌ PDF 打印失败: ' + (data.error || '未知错误'), 'error');
        } catch (ex) {
            showToast('❌ 通信失败: ' + ex.message, 'error');
        }
    };
    reader.readAsDataURL(file);
}

// --- Pro Maintenance (Expert Tab) ---
async function loadPrintersToMaintSelect() {
    populatePrinterSelect('maint-printer-select', { emptyLabel: '-- 选择诊断对象 --' });
}

async function inspectPrinter() {
    const id = document.getElementById('maint-printer-select').value;
    const info = printerConfigs.find(p => p.id === id);
    const finger = document.getElementById('maint-fingerprint');
    
    if (!info) {
        finger.innerHTML = '<p class="placeholder-note">请选择打印机</p>';
        return;
    }

    finger.innerHTML = `
        <div class="fingerprint-card">
            <div class="fingerprint-row"><b>逻辑名称:</b> ${info.name}</div>
            <div class="fingerprint-row"><b>物理地址:</b> ${info.address}</div>
            <div class="fingerprint-row"><b>通讯协议:</b> ${info.protocol}</div>
            <div class="fingerprint-row"><b>注册集群:</b> ${info.groupName || '未入群'}</div>
            <div class="fingerprint-row"><b>优先级权重:</b> ${info.priority}</div>
            <hr class="hr-thin">
            <div class="fingerprint-note">
                状态探针: <i>待深层扫描...</i>
            </div>
        </div>
    `;
}

async function sendMaintCommand(mode) {
    const id = document.getElementById('maint-printer-select').value;
    const info = printerConfigs.find(p => p.id === id);
    const cmd = document.getElementById('maint-command').value;
    const consoleEl = document.getElementById('maint-console');

    if (!info || !cmd) return showToast('请选定目标及指令内容', 'warning');

    const entry = document.createElement('div');
    entry.className = 'maint-line';
    entry.innerHTML = `<span class="maint-send">[SEND]</span> ${cmd}`;
    consoleEl.appendChild(entry);
    consoleEl.scrollTop = consoleEl.scrollHeight;

    try {
        const res = await secureFetch('/api/maintenance/command', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({
                address: info.address,
                type: info.type,
                command: cmd,
                isHex: mode === 'hex'
            })
        });
        const json = await readObjectJson(res);
        
        const respEntry = document.createElement('div');
        respEntry.className = 'maint-line';
        if (json.success) {
            respEntry.innerHTML = `<span class="maint-recv">[RECV]</span> ${json.data || '(空响应)'}`;
        } else {
            respEntry.innerHTML = `<span class="maint-err">[ERR]</span> ${json.message}`;
        }
        consoleEl.appendChild(respEntry);
    } catch (e) {
        const errEntry = document.createElement('div');
        errEntry.className = 'maint-line';
        errEntry.innerHTML = `<span class="maint-err">[NET]</span> ${e.message}`;
        consoleEl.appendChild(errEntry);
    }
    consoleEl.scrollTop = consoleEl.scrollHeight;
}

function clearMaintConsole() {
    const consoleEl = document.getElementById('maint-console');
    if (consoleEl) consoleEl.innerHTML = '<div class="text-dim">控制台已清理。</div>';
}

async function fetchDeepDiagnostic() {
    const id = document.getElementById('maint-printer-select').value;
    const info = printerConfigs.find(p => p.id === id);
    const statusEl = document.getElementById('deep-diag-status');
    const finger = document.getElementById('maint-fingerprint');

    if (!info) return showToast(T('msg_select_printer'), 'warning');

    statusEl.innerText = T('msg_diagnosing');
    try {
        const res = await secureFetch('/api/maintenance/diagnostics', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify({
                printerId: info.id,
                printerName: info.name,
                address: info.address,
                type: info.type,
                protocol: info.protocol
            })
        });
        const json = await readObjectJson(res);
        if (json.success) {
            const diag = json.data;
            renderDiagnosticCard(diag, statusEl, finger);
        } else {
            statusEl.innerText = T('msg_exec_fail', json.message);
        }
    } catch (e) {
        statusEl.innerText = T('msg_exec_fail', e.message);
    }
}

// --- System Parameters Management ---
async function loadSystemParams() {
    const res = await apiFetch('/api/config/system-params');
    const json = await readObjectJson(res);
    const body = document.querySelector('#sys-param-table tbody');
    if (!body || !json.success) return;

    body.innerHTML = '';
    const params = json.data || [];
    params.forEach(p => {
        let typeBadge = 'badge-success'; // Default Feature
        if (p.category === 'Config') typeBadge = 'badge-info';
        if (p.category === 'Const') typeBadge = 'badge-warning';

        body.innerHTML += `<tr>
            <td class="param-key"><b>${p.key}</b></td>
            <td class="param-value">${p.value}</td>
            <td><span class="badge ${typeBadge}">${p.category}</span></td>
            <td class="param-desc">${p.description || '-'}</td>
            <td>
                <button data-action="edit-system-param" data-key="${p.key}" class="btn btn-outline btn-xxs mr-5">✏️</button>
                <button data-action="delete-system-param" data-key="${p.key}" class="btn btn-outline btn-xxs btn-outline-danger">🗑️</button>
            </td>
        </tr>`;
    });
}

function editSystemParam(key) {
    // 简单实现：从 table row 抓取数据或直接重新 fetch (这里用 fetch 确保数据最新)
    // 为简便，直接遍历当前的 DOM 或全局变量最好，这里用 apiFetch 简单
    apiFetch('/api/config/system-params').then(readObjectJson).then(json => {
        const list = Array.isArray(json.data) ? json.data : [];
        const item = list.find(x => x.key === key);
        if(item) {
            document.getElementById('sys-param-key').value = item.key;
            document.getElementById('sys-param-val').value = item.value;
            document.getElementById('sys-param-desc').value = item.description || '';
            window.scrollTo({ top: document.body.scrollHeight, behavior: 'smooth' });
        }
    });
}

async function saveSystemParam() {
    const k = document.getElementById('sys-param-key').value.trim();
    const v = document.getElementById('sys-param-val').value.trim();
    const d = document.getElementById('sys-param-desc').value.trim();
    
    if(!k) return showToast('参数名不能为空', 'warning');

    // 自动推断 Category
    let cat = 'System';
    if(k.startsWith('Feature.')) cat = 'Feature';
    else if(k.startsWith('Config.')) cat = 'Config';
    else if(k.startsWith('Const.')) cat = 'Const';

    const payload = { key: k, value: v, description: d, category: cat };
    
    try {
        const res = await apiFetch('/api/config/system-params', {
            method: 'POST',
            headers: {'Content-Type': 'application/json'},
            body: JSON.stringify(payload)
        });
        const json = await readObjectJson(res);
        
        if (json.success) {
            showToast(`✅ 参数 [${k}] 已保存`);
            loadSystemParams();
            // Clear inputs
            document.getElementById('sys-param-key').value = '';
            document.getElementById('sys-param-val').value = '';
            document.getElementById('sys-param-desc').value = '';
        } else {
            showToast('保存失败: ' + json.message, 'error');
        }
    } catch (e) {
        showToast('通信异常: ' + e.message, 'error');
    }
}

async function deleteSystemParam(key) {
    if(!confirm(`确定要移除参数 [${key}] 吗？\n注意：如果代码依赖此参数，移除后可能导致服务异常或回退到硬编码默认值。`)) return;
    
    // Key 可能包含点号，需编码
    await apiFetch('/api/config/system-params/' + encodeURIComponent(key), { method: 'DELETE' });
    loadSystemParams();
}

async function maintAction(type) {
    const id = document.getElementById('maint-printer-select').value;
    const info = printerConfigs.find(p => p.id === id);
    if (!info) return showToast('先选打印机', 'warning');
    const payload = {
        printerId: info.id,
        printerName: info.name,
        address: info.address,
        type: info.type,
        protocol: info.protocol || 'ZPL'
    };

    try {
        if (type === 'calibrate') {
            const res = await apiFetch('/api/maintenance/diagnostic/calibrate', {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify(payload)
            });
            const json = await readObjectJson(res);
            if (json.success) showToast('✅ 校准命令下发成功');
            else showToast(`❌ 校准失败: ${json.message} ${json.errorCode ? `[${json.errorCode}]` : ''}`, 'error');
            return;
        }

        if (type === 'reset') {
            if(!confirm(T('msg_reset_confirm'))) return;
            const resetPayload = { ...payload, force: true, confirmation: 'FACTORY_RESET' };
            const res = await apiFetch('/api/maintenance/diagnostic/factory-reset', {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify(resetPayload)
            });
            const json = await readObjectJson(res);
            if (json.success) showToast('✅ 出厂重置命令已下发');
            else showToast(`❌ 重置失败: ${json.message} ${json.errorCode ? `[${json.errorCode}]` : ''}`, 'error');
            return;
        }

        if (type === 'odometer') {
            const res = await apiFetch('/api/maintenance/diagnostic/odometer', {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify(payload)
            });
            const json = await readObjectJson(res);
            if (json.success) {
                const text = json.data ? JSON.stringify(json.data, null, 2) : '(empty)';
                const consoleEl = document.getElementById('maint-console');
                if (consoleEl) {
                    const item = document.createElement('div');
                    item.className = 'maint-line';
                    item.innerHTML = `<span class="maint-send">[ODOMETER]</span> <pre class="inline-pre">${text}</pre>`;
                    consoleEl.appendChild(item);
                    consoleEl.scrollTop = consoleEl.scrollHeight;
                }
                showToast('✅ 里程信息读取成功');
            } else {
                showToast(`❌ 读取里程失败: ${json.message} ${json.errorCode ? `[${json.errorCode}]` : ''}`, 'error');
            }
            return;
        }

        if (type === 'clean') {
            const res = await apiFetch('/api/maintenance/diagnostic/self-test', {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify(payload)
            });
            const json = await readObjectJson(res);
            if (json.success) showToast('✅ 已触发设备自检，请按维护手册执行清洁');
            else showToast(`❌ 自检失败: ${json.message} ${json.errorCode ? `[${json.errorCode}]` : ''}`, 'error');
            return;
        }
    } catch (e) {
        showToast(`❌ 维护操作失败: ${e.message}`, 'error');
    }
}

// --- 初始数据加载与全局监听 ---
window.addEventListener('DOMContentLoaded', () => {
    bindDeclarativeActions();

    // 1. 初始化 Tab (默认显示作业)
    showTab('scenarios');

    // 2. 初始化国际化
    applyTranslations();
    updateLangUI();

    // 3. 全局点击监控：点击下拉菜单以外区域自动收起
    document.addEventListener('click', (e) => {
        const drop = document.getElementById('lang-dropdown');
        if (!drop) return;
        
        // 如果点击的目标不在下拉菜单容器内，则强制关闭
        if (!drop.contains(e.target)) {
            drop.classList.remove('active');
        }
    });

    // 4. 初始化鉴权与数据加载
    initAuth();
    loadScenarios();
    
    // 5. 启动打印状态轮询 (8s 为工业环境下的平衡频率)
    setInterval(() => {
        refreshPrinterStatuses();
    }, 8000);
});

function refreshDynamicContent() {
    // 同步更新语言下拉菜单 UI
    updateLangUI();
    
    // 刷新核心业务面板数据
    loadScenarios();
    loadHardware();
    loadHardwareEvents();
    
    // 如果当前在审计日志页，同步刷新内容
    const activeTab = document.querySelector('.tab-content.active');
    if (activeTab && activeTab.id === 'tab-monitor') {
        loadLogs(currentLogPage);
    }
}
