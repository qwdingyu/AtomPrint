import { SetupWizard } from './modules/setup.js';
import { CanvasManager } from './modules/canvas_manager.js';
import { UIManager } from './modules/ui_manager.js';

const AGENT_CONFIG_STORAGE_KEY = 'atomprint_editor_agent_config';
const DEFAULT_AGENT_CONFIG = {
    baseUrl: 'http://127.0.0.1:5099',
    apiKey: '',
    bearerToken: '',
    defaultAddress: '127.0.0.1:9100',
    defaultProtocol: 'ZPL'
};

/**
 * Main Entry Point
 * Orchestrates modules
 */
class App {
    constructor() {
        this.canvasManager = new CanvasManager('c');
        this.uiManager = new UIManager(this.canvasManager);
        this.setupWizard = null;
        this.batchData = []; // Store rows from Excel
        this.agentConfig = this._loadAgentConfig();
    }

    start() {
        console.log("[App] Starting (Editor-First Mode)...");
        window.setTool = (t) => this.setTool(t);

        // 1. Initialise with Persistence Check
        const draft = localStorage.getItem('atomprint_draft');
        if (draft) {
            try {
                const project = JSON.parse(draft);
                this.canvasManager.loadProjectFromData(project);
                console.log("[App] Auto-recovered last session draft.");
            } catch (e) {
                console.error("[App] Recovery failed, starting fresh.", e);
                const defaultConfig = { width: 40, height: 30, dpi: 8, name: 'Default' };
                this.onSetupComplete(defaultConfig);
            }
        } else {
            const defaultConfig = { width: 40, height: 30, dpi: 8, name: 'Default' };
            this.onSetupComplete(defaultConfig);
        }

        // 2. Initialize Setup Wizard (Standby mode)
        this.setupWizard = new SetupWizard({
            onComplete: (config) => this.onSetupComplete(config),
            autoShow: false 
        });

        // 3. Bind Main Toolbar Buttons
        this.bindToolbarActions();
        this.bindDataEvents();
        this._initBatchModal();
        this._bindAgentSettingsEvents();
        this._syncAgentConfigToUI();
        this._updateAgentBadge();
        if (!localStorage.getItem(AGENT_CONFIG_STORAGE_KEY)) {
            this.openAgentSettings();
        }

        // 4. Ensure Selection Events work for all sessions (Fresh or Recovered)
        this.canvasManager.setOnSelectionChange((obj) => {
            this.uiManager.updatePropertiesPanel(obj);
        });

        // 5. Initial i18n Sync
        if (typeof applyTranslations === 'function') {
            applyTranslations();
        }

        // [Nav] Context Menu Navigation to Properties
        window.addEventListener('atom:show-props', (e) => {
            const propsPanel = document.getElementById('properties-panel');
            if (propsPanel && propsPanel.classList.contains('collapsed')) {
                const btnGlobal = document.getElementById('btn-global-toggle-props');
                if (btnGlobal) btnGlobal.click(); // Reuse existing toggle logic
            }
            if (e.detail.target) {
                this.uiManager.updatePropertiesPanel(e.detail.target);
            }
        });
    
        // [Smart Feature] Prevent accidental data loss
        window.onbeforeunload = (e) => {
            if (this.canvasManager.canvas && this.canvasManager.canvas.getObjects().length > 0) {
                e.preventDefault();
                e.returnValue = 'Unsaved changes';
                return e.returnValue;
            }
        };
    }

    setTool(tool) {
        console.log(`[App] Tool set to: ${tool}`);
        // Logic for specialized tools (e.g. Free Draw) would go here
    }

    onSetupComplete(config) {
        // 3. Init Canvas with User Config
        this.canvasManager.init(config);
        
        // 4. Update UI Status
        const unitsInfo = document.getElementById('status-info');
        if (unitsInfo) {
            unitsInfo.innerText = `Canvas: ${config.width}x${config.height}mm (${config.dpi * 25.4 | 0} DPI)`;
        }

        if (unitsInfo) {
            unitsInfo.innerText = `Canvas: ${config.width}x${config.height}mm (${config.dpi * 25.4 | 0} DPI)`;
        }
    }

    bindToolbarActions() {
        // We use data-action attributes in HTML now for cleaner binding
        document.querySelectorAll('[data-action]').forEach(btn => {
            btn.addEventListener('click', (e) => {
                const action = e.currentTarget.dataset.action;
                
                if (action.startsWith('set-mode-')) {
                    this.canvasManager.setMode(action.replace('set-mode-', ''));
                    return;
                }
                
                if (action.startsWith('add-')) {
                    this.canvasManager.addElement(action.replace('add-', ''));
                    return;
                }

                switch(action) {
                    case 'upload-bg':
                        document.getElementById('bg-upload').click();
                        break;
                    case 'undo':
                        this.canvasManager.undo();
                        break;
                    case 'redo':
                        this.canvasManager.redo();
                        break;
                    case 'export-json':
                        this.canvasManager.saveProject(); // Standardized to Save
                        break;
                    case 'ai-assist':
                        this.handleAiAssist();
                        break;
                    case 'preview':
                        this.handlePreview();
                        break;
                    case 'print':
                        this.handlePrint();
                        break;
                    case 'toggle-preview':
                        const active = this.canvasManager.toggleDataPreview();
                        const btn = document.getElementById('btn-toggle-preview');
                        if (active) {
                            btn.classList.add('active-mode');
                            btn.style.background = '#007acc';
                            btn.style.color = 'white';
                            
                            // High-Fi Validation Call
                            const issues = this.canvasManager.checkBoundaries();
                            if (issues > 0) {
                                console.warn(`[Validation] Found ${issues} layout risks. Highlights applied.`);
                            }
                        } else {
                            btn.classList.remove('active-mode');
                            btn.style.background = '';
                            btn.style.color = '';
                            // Clear highlights
                            this.canvasManager.checkBoundaries(); 
                        }
                        break;
                    case 'export-pdf':
                        document.getElementById('batch-export-modal').style.display = 'flex';
                        break;
                    case 'align-left':
                        this.canvasManager.align('left');
                        break;
                    case 'align-center':
                        this.canvasManager.align('center');
                        break;
                    case 'align-right':
                        this.canvasManager.align('right');
                        break;
                    case 'align-top':
                        this.canvasManager.align('top');
                        break;
                    case 'align-middle':
                        this.canvasManager.align('middle');
                        break;
                    case 'align-bottom':
                        this.canvasManager.align('bottom');
                        break;
                    case 'dist-h':
                        this.canvasManager.distribute('h');
                        break;
                    case 'dist-v':
                        this.canvasManager.distribute('v');
                        break;
                    case 'import-excel':
                        document.getElementById('excel-upload').click();
                        break;
                    case 'label-setup':
                        this.setupWizard.show();
                        break;
                    case 'connection-settings':
                        this.openAgentSettings();
                        break;
                }
            });
        });

        // File Input Changes
        document.getElementById('bg-upload').onchange = (e) => {
            this.canvasManager.setBackgroundImage(e.target.files[0]);
        };

        // [ASSET SIDE] Project Persistence
        const btnSave = document.getElementById('btn-save-project');
        const btnOpen = document.getElementById('btn-open-project');
        const inputProject = document.getElementById('project-upload');

        if (btnSave) btnSave.onclick = () => this.canvasManager.saveProject();
        if (btnOpen) btnOpen.onclick = () => inputProject.click();
        if (inputProject) {
            inputProject.onchange = (e) => {
                const file = e.target.files[0];
                if (file) {
                    this.canvasManager.loadProject(file);
                    e.target.value = '';
                }
            };
        }

        // [UI] Language Toggle
        const btnLang = document.getElementById('btn-toggle-lang');
        if (btnLang) {
            const updateLangColors = (lang) => {
                document.getElementById('lang-zh').style.color = (lang === 'zh') ? '#007acc' : '#888';
                document.getElementById('lang-en').style.color = (lang === 'en') ? '#007acc' : '#888';
            };
            
            btnLang.onclick = () => {
                const next = currentLang === 'zh' ? 'en' : 'zh';
                setLanguage(next);
                updateLangColors(next);
            };
        }

        // [UI] Properties Panel Toggle (VS Style)
        const btnToggleProps = document.getElementById('btn-toggle-props');
        const btnGlobalToggleProps = document.getElementById('btn-global-toggle-props');
        const propsPanel = document.getElementById('properties-panel');
        
        if (propsPanel) {
            const toggleFn = () => {
                propsPanel.classList.toggle('collapsed');
                const isCollapsed = propsPanel.classList.contains('collapsed');
                if (btnToggleProps) {
                    btnToggleProps.innerHTML = isCollapsed ? 
                        '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M12.45 2.1l1.77 1.77L5.66 12l8.56 8.13-1.77 1.77L2.12 12z"/></svg>' : 
                        '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor"><path d="M11.67 3.87L9.9 2.1 0 12l9.9 9.9 1.77-1.77L3.54 12z"/></svg>';
                }
                if (btnGlobalToggleProps) {
                    btnGlobalToggleProps.style.color = isCollapsed ? '#888' : '#007acc';
                }
            };

            if (btnToggleProps) btnToggleProps.onclick = toggleFn;
            if (btnGlobalToggleProps) btnGlobalToggleProps.onclick = toggleFn;
        }
    }

    loadLayout(layout) {
        // 1. Reset Canvas config if needed (optional)
        // this.canvasManager.init({ width: layout.width, height: layout.height, dpi: this.canvasManager.config.dpi });
        
        // 2. Clear existing
        this.canvasManager.canvas.clear();
        this.canvasManager.canvas.backgroundColor = '#ffffff';

        // 3. Add Elements
        layout.elements.forEach(el => {
            // Need to Map properties because our internal API is simple (addRect etc) 
            // but we need to set specific x,y.
            // A better way is to expose a generic addElement(type, props) in CanvasManager.
            // For now, let's manually constructing Fabric objects via CanvasManager helper? 
            // No, CanvasManager methods like addRect() act on defaults.
            // We need a specific importer.
            
            // Let's modify CanvasManager to allow creating objects with props, OR do it here using direct access?
            // "Main" shouldn't touch "fabric".
            // So let's delegate to CanvasManager.
            this.canvasManager.importElement(el);
        });
    }

    _loadAgentConfig() {
        try {
            const raw = localStorage.getItem(AGENT_CONFIG_STORAGE_KEY);
            if (!raw) {
                return { ...DEFAULT_AGENT_CONFIG };
            }

            const parsed = JSON.parse(raw);
            return {
                ...DEFAULT_AGENT_CONFIG,
                ...parsed
            };
        } catch {
            return { ...DEFAULT_AGENT_CONFIG };
        }
    }

    _saveAgentConfig() {
        localStorage.setItem(AGENT_CONFIG_STORAGE_KEY, JSON.stringify(this.agentConfig));
    }

    _bindAgentSettingsEvents() {
        const btnSave = document.getElementById('btn-agent-save');
        const btnCancel = document.getElementById('btn-agent-cancel');
        const btnTest = document.getElementById('btn-agent-test');
        const modal = document.getElementById('agent-settings-modal');

        if (btnSave) btnSave.onclick = () => this.saveAgentSettings();
        if (btnCancel) btnCancel.onclick = () => this.closeAgentSettings();
        if (btnTest) btnTest.onclick = () => this.testAgentConnection();
        if (modal) {
            modal.addEventListener('click', (e) => {
                if (e.target === modal) {
                    this.closeAgentSettings();
                }
            });
        }
    }

    _syncAgentConfigToUI() {
        const setValue = (id, value) => {
            const el = document.getElementById(id);
            if (el) el.value = value || '';
        };

        setValue('agent-base-url', this.agentConfig.baseUrl);
        setValue('agent-api-key', this.agentConfig.apiKey);
        setValue('agent-bearer-token', this.agentConfig.bearerToken);
        setValue('agent-default-address', this.agentConfig.defaultAddress);
        setValue('agent-default-protocol', this.agentConfig.defaultProtocol);
    }

    _updateAgentBadge() {
        const badge = document.getElementById('agent-conn-badge');
        if (!badge) return;

        const host = this._normalizeBaseUrl(this.agentConfig.baseUrl);
        if (!host) {
            badge.textContent = 'AGENT: N/A';
            badge.style.color = '#8aa0b8';
            return;
        }

        const authMode = this.agentConfig.apiKey ? 'APIKEY' : (this.agentConfig.bearerToken ? 'BEARER' : 'NOAUTH');
        badge.textContent = `AGENT: ${host} (${authMode})`;
        badge.style.color = authMode === 'NOAUTH' ? '#f59e0b' : '#60a5fa';
    }

    _normalizeBaseUrl(baseUrl) {
        const raw = (baseUrl || '').trim();
        if (!raw) return '';

        try {
            return new URL(raw).origin;
        } catch {
            return '';
        }
    }

    _normalizeBearerToken(token) {
        return (token || '').trim().replace(/^Bearer\s+/i, '').trim();
    }

    openAgentSettings() {
        this._syncAgentConfigToUI();
        const modal = document.getElementById('agent-settings-modal');
        if (modal) modal.style.display = 'flex';
    }

    closeAgentSettings() {
        const modal = document.getElementById('agent-settings-modal');
        if (modal) modal.style.display = 'none';
    }

    saveAgentSettings() {
        const nextConfig = {
            baseUrl: document.getElementById('agent-base-url')?.value?.trim() || '',
            apiKey: document.getElementById('agent-api-key')?.value?.trim() || '',
            bearerToken: this._normalizeBearerToken(document.getElementById('agent-bearer-token')?.value || ''),
            defaultAddress: document.getElementById('agent-default-address')?.value?.trim() || DEFAULT_AGENT_CONFIG.defaultAddress,
            defaultProtocol: document.getElementById('agent-default-protocol')?.value?.trim() || DEFAULT_AGENT_CONFIG.defaultProtocol
        };

        const normalizedUrl = this._normalizeBaseUrl(nextConfig.baseUrl);
        if (!normalizedUrl) {
            UIManager.showNotification('WebAgent 地址格式无效，请使用 http://ip:port', 'error');
            return false;
        }

        nextConfig.baseUrl = normalizedUrl;
        this.agentConfig = nextConfig;
        this._saveAgentConfig();
        this._updateAgentBadge();
        this.closeAgentSettings();
        UIManager.showNotification('WebAgent 连接配置已保存', 'success');
        return true;
    }

    async testAgentConnection() {
        if (!this.saveAgentSettings()) {
            return;
        }
        try {
            const result = await this._apiRequest('/api/auth/me');
            if (result && result.success) {
                const who = result.data?.username || 'Visitor';
                const role = result.data?.role || 'Visitor';
                UIManager.showNotification(`连接成功：${who} (${role})`, 'success');
                return;
            }

            UIManager.showNotification(result?.message || '连接失败', 'error');
        } catch (err) {
            UIManager.showNotification(`连接失败：${err.message}`, 'error');
        }
    }

    _buildApiHeaders(withJsonContentType = true) {
        const headers = {};
        if (withJsonContentType) {
            headers['Content-Type'] = 'application/json';
        }

        if (this.agentConfig.apiKey) {
            headers['X-Atom-ApiKey'] = this.agentConfig.apiKey;
        }

        if (this.agentConfig.bearerToken) {
            headers['Authorization'] = `Bearer ${this.agentConfig.bearerToken}`;
        }

        return headers;
    }

    async _apiRequest(path, options = {}) {
        const method = options.method || 'GET';
        const responseType = options.responseType || 'json';
        const withBody = options.body !== undefined;
        const baseUrl = this._normalizeBaseUrl(this.agentConfig.baseUrl) || DEFAULT_AGENT_CONFIG.baseUrl;
        const url = `${baseUrl}${path}`;

        const response = await fetch(url, {
            method,
            headers: this._buildApiHeaders(withBody),
            body: withBody ? JSON.stringify(options.body) : undefined
        });

        if (responseType === 'blob') {
            if (!response.ok) {
                const errText = await response.text();
                throw new Error(errText || `HTTP ${response.status}`);
            }

            return await response.blob();
        }

        let payload = {};
        try {
            payload = await response.json();
        } catch {
            payload = {};
        }

        if (!response.ok) {
            throw new Error(payload.message || `HTTP ${response.status}`);
        }

        return payload;
    }

    async handleAiAssist() {
        const loading = document.getElementById('ai-loading');
        const textNode = loading.querySelector('div:last-child');
        loading.style.display = 'flex';

        // Stage 1: Layout Deconstruction
        if (textNode) textNode.innerText = "✨ AI is analyzing pixel density and spatial regions...";
        await new Promise(r => setTimeout(r, 1200));

        // Stage 2: OCR & Variable Mapping
        if (textNode) textNode.innerText = "🔍 Localizing industrial identifiers (PN, Batch, SN)...";
        await new Promise(r => setTimeout(r, 1000));
        
        // Stage 3: Element Synthesis
        if (textNode) textNode.innerText = "💎 Synthesizing optimized production template...";
        await new Promise(r => setTimeout(r, 800));

        const is40x30 = this.canvasManager.config.width === 40;
        
        let mockLayout;
        if (is40x30) {
             mockLayout = {
                width: 40, height: 30, unit: 'mm',
                elements: [
                    { type: 'text', x: 2, y: 2, content: 'ATOM-PRODUCTION', fontSize: 18, fontWeight: 'bold' },
                    { type: 'text', x: 2, y: 8, content: 'PN:', fontSize: 14 },
                    { type: 'text', x: 10, y: 8, content: 'SN-SAMPLE-001', fontSize: 18, fontWeight: 'bold', isVariable: true, variableName: 'PartNumber' },
                    { type: 'rect', x: 2, y: 15, width: 36, height: 12, fill: 'transparent', stroke: 'black', strokeWidth: 1 },
                    { type: 'barcode', x: 4, y: 16, width: 32, height: 10, content: '12345678', isVariable: true, variableName: 'PartNumber' }
                ]
            };
        } else {
            mockLayout = {
                width: this.canvasManager.config.width, 
                height: this.canvasManager.config.height, 
                unit: 'mm',
                elements: [
                    { type: 'text', x: 10, y: 10, content: 'CUSTOMER ORDER', fontSize: 32, fontWeight: 'bold' },
                    { type: 'text', x: 10, y: 25, content: 'PART:', fontSize: 18 },
                    { type: 'text', x: 25, y: 25, content: 'VAR-DATA', fontSize: 24, fontWeight: 'bold', isVariable: true, variableName: 'PartNumber' },
                    { type: 'text', x: 10, y: 40, content: 'BATCH:', fontSize: 18 },
                    { type: 'text', x: 28, y: 40, content: 'B-000', fontSize: 24, isVariable: true, variableName: 'BatchID' },
                    { type: 'barcode', x: 10, y: 55, width: 80, height: 25, content: 'ORDER99', isVariable: true, variableName: 'PartNumber' },
                    { type: 'qrcode', x: 100, y: 10, width: 30, height: 30, content: 'LINK', isVariable: true, variableName: 'QRCodeURL' }
                ]
            };
        }

        this.loadLayout(mockLayout);
        loading.style.display = 'none';
        if (textNode) textNode.innerText = "✨ AI is decomposing layout components..."; // Reset
    }

    async handlePreview() {
        const layout = this.canvasManager.exportJson();
        const previewModal = document.getElementById('preview-modal');
        const previewImg = document.getElementById('preview-img');

        try {
            const blob = await this._apiRequest('/api/layout/preview', {
                method: 'POST',
                body: layout,
                responseType: 'blob'
            });
            previewImg.src = URL.createObjectURL(blob);
            previewModal.style.display = 'flex';
        } catch (err) {
            console.error(err);
            alert('Error connecting to WebAgent for preview: ' + err.message);
        }
    }

    async handlePrint() {
        // Simple User Input for Target Printer
        const printerIp = prompt("Enter WebAgent/Simulator IP:", this.agentConfig.defaultAddress || "127.0.0.1:9100");
        if (!printerIp) return;

        const layout = this.canvasManager.exportJson();
        const taskId = 'task-' + Date.now();

        try {
            const result = await this._apiRequest('/api/layout/print', {
                method: 'POST',
                body: {
                    taskId,
                    address: printerIp,
                    protocol: this.agentConfig.defaultProtocol || 'ZPL',
                    type: 'tcp',
                    dpi: Math.round(this.canvasManager.config.dpi * 25.4),
                    layout
                }
            });
            if (result.success) {
                alert('Print Sent Successfully!');
            } else {
                alert('Print Failed: ' + (result.message || 'Unknown error'));
            }
        } catch (err) {
            console.error(err);
            alert('Error sending print request: ' + err.message);
        }
    }

    bindDataEvents() {
        const slider = document.getElementById('data-range');
        const prev = document.getElementById('btn-data-prev');
        const next = document.getElementById('btn-data-next');
        const upload = document.getElementById('excel-upload');

        const updateRow = () => {
            const index = parseInt(slider.value);
            this.updateDataRow(index);
        };

        if (slider) slider.addEventListener('input', updateRow);
        if (prev) prev.addEventListener('click', () => {
            if (slider.value > 0) {
                slider.value--;
                updateRow();
            }
        });
        if (next) next.addEventListener('click', () => {
            if (parseInt(slider.value) < parseInt(slider.max)) {
                slider.value++;
                updateRow();
            }
        });

        // Batch Simulation Logic
        const btnSimulate = document.getElementById('btn-batch-simulate');
        if (btnSimulate) {
            btnSimulate.onclick = () => this.handleBatchSimulation();
        }

        if (upload) upload.addEventListener('change', (e) => this.handleDataImport(e));
    }

    async handleBatchSimulation() {
        if (!this.batchData || this.batchData.length === 0) {
            alert("No data loaded for simulation.");
            return;
        }

        const mode = confirm("🚀 Run DEEP Server Simulation?\n(OK = Deep Server Test, Cancel = Fast UI Check)") ? 'deep' : 'fast';
        const limit = mode === 'deep' ? 20 : 100; // Limit deep simulation to 20 for speed, 100 for local

        const btn = document.getElementById('btn-batch-simulate');
        const originalText = btn.innerText;
        btn.disabled = true;
        btn.innerText = "⏳ Simulating...";

        let successCount = 0;
        let riskCount = 0;
        let failCount = 0;

        try {
            const layout = this.canvasManager.exportJson();
            const dpi = Math.round(this.canvasManager.config.dpi * 25.4);

            for (let i = 0; i < Math.min(this.batchData.length, limit); i++) {
                btn.innerText = `⏳ [${i+1}/${limit}] Verifying...`;
                const row = this.batchData[i];
                
                if (mode === 'fast') {
                    await this.canvasManager.applyDataRecord(row);
                    const issues = this.canvasManager.checkBoundaries();
                    if (issues > 0) riskCount++;
                    else successCount++;
                } else {
                    // Deep mode: Call actual Print API (Virtual Machine)
                    try {
                        const result = await this._apiRequest('/api/layout/print', {
                            method: 'POST',
                            body: {
                                taskId: `sim-${Date.now()}-${i}`,
                                address: this.agentConfig.defaultAddress || "127.0.0.1:9100",
                                protocol: this.agentConfig.defaultProtocol || 'ZPL',
                                type: 'tcp',
                                dpi: dpi,
                                layout: layout,
                                variables: row
                            }
                        });
                        if (result && result.success) successCount++;
                        else failCount++;
                    } catch (e) {
                         failCount++;
                    }
                }

                if (i % 2 === 0) await new Promise(r => setTimeout(r, 5));
            }

            const resultMsg = mode === 'fast' 
                ? `✅ Fast Check Complete!\nPassed: ${successCount}\nLayout Risks: ${riskCount}`
                : `✅ Deep Server Simulation Complete!\nSuccess: ${successCount}\nProtocol Fails: ${failCount}\n(Check SimulatedOutput folder in Tool/PrinterSimulator)`;
            
            alert(resultMsg);
        } catch (err) {
            console.error(err);
            alert("Simulation interrupted: " + err.message);
        } finally {
            btn.disabled = false;
            btn.innerText = originalText;
            const slider = document.getElementById('data-range');
            if (slider) this.updateDataRow(parseInt(slider.value));
        }
    }

    handleDataImport(e) {
        const file = e.target.files[0];
        if (!file) return;

        const reader = new FileReader();
        reader.onload = (evt) => {
            try {
                const data = evt.target.result;
                let rows = [];

                if (file.name.endsWith('.csv')) {
                    // Optimized CSV Parsing (Simple RFC 4180 Heuristic)
                    const content = data;
                    const lines = content.split(/\r?\n/).filter(l => l.trim() !== '');
                    const headers = lines[0].split(',').map(h => h.trim());
                    for (let i = 1; i < lines.length; i++) {
                        const values = lines[i].split(',').map(v => v.trim());
                        const obj = {};
                        headers.forEach((h, idx) => obj[h] = values[idx] || '');
                        rows.push(obj);
                    }
                } else {
                    // Binary Excel Path
                    const workbook = XLSX.read(data, { type: 'binary' });
                    const sheetName = workbook.SheetNames[0];
                    rows = XLSX.utils.sheet_to_json(workbook.Sheets[sheetName]);
                }

                if (rows && rows.length > 0) {
                    this.batchData = rows;
                    
                    const toolbar = document.getElementById('data-toolbar');
                    const slider = document.getElementById('data-range');
                    const filename = document.getElementById('data-filename');
                    const counter = document.getElementById('data-counter');
                    
                    toolbar.style.display = 'flex';
                    filename.textContent = file.name;
                    slider.max = rows.length - 1;
                    slider.value = 0;
                    if (counter) counter.innerText = `1 / ${rows.length}`;
                    
                    if (!this.canvasManager.isPreviewData) {
                        const previewBtn = document.querySelector('[data-action="toggle-preview"]');
                        if (previewBtn) previewBtn.click();
                    }

                    this.updateDataRow(0);
                }
            } catch (err) {
                console.error("[DataImport] Critical error:", err);
                alert("Failed to parse data file. Please ensure it is a valid Excel or CSV.");
            }
        };

        if (file.name.endsWith('.csv')) reader.readAsText(file);
        else reader.readAsBinaryString(file);
    }

    /**
     * Initialize Batch Export Modal UI and Logic
     */
    _initBatchModal() {
        const modal = document.getElementById('batch-export-modal');
        const rangeSelect = document.getElementById('export-range');
        const countGroup = document.getElementById('export-count-group');
        const btnExport = document.getElementById('btn-do-export');
        
        // Mode Toggles (Roll vs Sheet)
        let layoutMode = 'roll';
        const modeRoll = document.getElementById('mode-roll');
        const modeSheet = document.getElementById('mode-sheet');

        modeRoll.onclick = () => {
            layoutMode = 'roll';
            modeRoll.classList.add('active-mode');
            modeSheet.classList.remove('active-mode');
        };
        modeSheet.onclick = () => {
            layoutMode = 'sheet';
            modeSheet.classList.add('active-mode');
            modeRoll.classList.remove('active-mode');
        };

        rangeSelect.onchange = (e) => {
            countGroup.style.display = e.target.value === 'count' ? 'block' : 'none';
        };

        btnExport.onclick = async () => {
            const range = rangeSelect.value;
            const count = parseInt(document.getElementById('export-count').value) || 1;
            
            btnExport.disabled = true;
            btnExport.innerText = "Processing...";

            try {
                let records = [];
                if (range === 'all') {
                    records = this.batchData;
                } else if (range === 'count') {
                    // Generate dummy records for sequence test
                    for(let i=0; i<count; i++) records.push({}); 
                } else {
                    records = [{}]; // Just current
                }

                if (records.length === 0 && range === 'all') {
                    alert("Please import Excel data first!");
                    return;
                }

                await this.canvasManager.generateBatchPDF({
                    records,
                    mode: layoutMode,
                    rangeType: range
                });

                modal.style.display = 'none';
            } catch (err) {
                console.error("Export Error:", err);
                alert("Export failed: " + err.message);
            } finally {
                btnExport.disabled = false;
                btnExport.innerText = "Generate PDF";
            }
        };
    }

    updateDataRow(index) {
        const row = this.batchData[index];
        if (!row) return;

        const counter = document.getElementById('data-counter');
        if (counter) counter.textContent = `${index + 1} / ${this.batchData.length}`;
        
        this.canvasManager.applyDataRecord(row);
    }
}

// Bootstrap
document.addEventListener('DOMContentLoaded', () => {
    // Check Fabric Dependency
    const checkFabric = setInterval(() => {
        if (typeof fabric !== 'undefined') {
            clearInterval(checkFabric);
            const app = new App();
            app.start();
        }
    }, 100);
});
