/**
 * AtomPrint Canvas - Base Core
 * Initializes the Fabric.js canvas, grid, and navigation events.
 */

import { ContextMenu } from './context_menu.js';
import { initAligningGuidelines } from './aligning_guidelines.js';
import { HistoryManager } from './history_manager.js';
import { Validator } from './validator.js';
import { ElementFactory } from './element_factory.js';
import { ProjectManager } from './project_manager.js';
import { BarcodeEngine } from './barcode_engine.js';
import { DataMapper } from './data_mapper.js';
import { AlignmentTools } from './alignment_tools.js';

export class CanvasManager {
    constructor(canvasId) {
        this.canvasId = canvasId;
        this.canvas = null;
        this.onSelectionCallback = null;
        this.contextMenu = null;
        
        // Modules
        this.historyManager = new HistoryManager(this);
        this._selectionOrder = []; // Track selection order for alignment anchors
        
        this.isPreviewData = false;
        this.currentMode = 'select'; // Default mode
        this.config = null;
    }

    init(config) {
        this.config = config;
        const widthPx = config.width * config.dpi;
        const heightPx = config.height * config.dpi;

        console.log(`[CanvasManager] Init Canvas: ${widthPx}x${heightPx}px`);

        if (this.canvas) {
            this.canvas.setDimensions({ width: widthPx, height: heightPx });
            this._renderGrid();
            this.fitToViewport();
            return;
        }

        this.canvas = new fabric.Canvas(this.canvasId, {
            width: widthPx,
            height: heightPx,
            backgroundColor: '#ffffff',
            preserveObjectStacking: true,
            selection: true,
            imageSmoothingEnabled: false 
        });

        this.contextMenu = new ContextMenu(this);
        initAligningGuidelines(this.canvas);

        fabric.Object.prototype.transparentCorners = false;
        fabric.Object.prototype.cornerColor = '#007acc';
        fabric.Object.prototype.borderColor = '#007acc';
        fabric.Object.prototype.padding = 6;

        this._bindEvents();
        this._bindZoomEvents();
        this._bindPanningEvents(); 
        this._renderGrid();
        
        setTimeout(() => this.fitToViewport(), 100);
        this.saveHistory(); 
    }

    fitToViewport() {
        if (!this.canvas || !this.config) return;
        const container = document.getElementById('canvas-container');
        if (!container || container.clientWidth === 0) return;

        const pad = 60;
        const availableW = container.clientWidth - pad;
        const availableH = container.clientHeight - pad;

        // SCALE TO FILL: Small labels should be zoomed in to see clearly
        const scaleX = availableW / this.canvas.width;
        const scaleY = availableH / this.canvas.height;
        const zoom = Math.min(scaleX, scaleY);

        this.canvas.setZoom(zoom);
        
        // Use center of container for viewport
        const offsetX = (container.clientWidth - this.canvas.width * zoom) / 2;
        const offsetY = (container.clientHeight - this.canvas.height * zoom) / 2;
        
        const vpt = this.canvas.viewportTransform;
        vpt[4] = offsetX;
        vpt[5] = offsetY;
        
        this.canvas.requestRenderAll();
        this._updateZoomUI();
    }

    _bindEvents() {
        const _self = this;

        const handleSelection = (target) => {
            // DEFER panel update to next frame to prevent event loop choking/sticky mouse
            if (_self.onSelectionCallback) {
                requestAnimationFrame(() => _self.onSelectionCallback(target));
            }
        };

        this.canvas.on('selection:created', (e) => handleSelection(e.target));
        this.canvas.on('selection:updated', (e) => handleSelection(e.target));
        this.canvas.on('selection:cleared', () => handleSelection(null));

        // Disable panel update during drag/scaling to prevent feedback loops
        this.canvas.on('object:moving', () => {}); 
        this.canvas.on('object:scaling', () => {});

        this.canvas.on('object:modified', (e) => {
            handleSelection(e.target);
            _self.saveHistory();
        });

        this.canvas.on('object:added', (e) => {
            if (!this.historyManager.isProcessing && e.target.name !== 'background-ghost') {
                this.saveHistory();
            }
        });

        this.canvas.on('object:removed', () => {
             if (!this.historyManager.isProcessing) this.saveHistory();
        });

        document.addEventListener('keydown', (e) => {
            const forbiddenTags = ['INPUT', 'TEXTAREA', 'SELECT'];
            if (forbiddenTags.includes(document.activeElement.tagName)) return;

            if ((e.key === 'Delete' || e.key === 'Backspace') && this.canvas) {
                const active = this.canvas.getActiveObject();
                if (active && !active.isEditing) {
                    if (active.type === 'activeSelection') {
                        active.forEachObject(o => this.canvas.remove(o));
                        this.canvas.discardActiveObject();
                    } else {
                        this.canvas.remove(active);
                    }
                    this.canvas.requestRenderAll();
                    if (_self.onSelectionCallback) _self.onSelectionCallback(null);
                }
            }
            
            if (e.ctrlKey || e.metaKey) {
                if (e.key === 'z') { e.preventDefault(); this.undo(); }
                if (e.key === 'y') { e.preventDefault(); this.redo(); }
                if (e.key === 'c') { e.preventDefault(); this.copy(); }
                if (e.key === 'v') { e.preventDefault(); this.paste(); }
            }

            const active = this.canvas.getActiveObject();
            if (active && !active.isEditing && ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(e.key)) {
                e.preventDefault();
                const step = e.shiftKey ? this.config.dpi * 5 : this.config.dpi; 
                switch (e.key) {
                    case 'ArrowLeft': active.set('left', active.left - step); break;
                    case 'ArrowRight': active.set('left', active.left + step); break;
                    case 'ArrowUp': active.set('top', active.top - step); break;
                    case 'ArrowDown': active.set('top', active.top + step); break;
                }
                active.setCoords();
                this.canvas.requestRenderAll();
                this.saveHistory();
                if (this.onSelectionCallback) this.onSelectionCallback(active);
            }
        });

        // Interpretation Badges (floating blue labels for barcodes)
        this.canvas.on('after:render', () => {
            if (this.isExporting) return;
            this.canvas.getObjects().forEach(obj => {
                if (['barcode', 'qrcode', 'datamatrix'].includes(obj.atomType)) {
                    // Badge is ALWAYS shown (Industrial requirement)
                    this.drawInterpretationBadge(obj);
                }
            });
        });
    }

    drawInterpretationBadge(obj) {
        if (obj.visible === false || this.isExporting) return;
        
        const ctx = this.canvas.getContext();
        const data = obj.barcodeData || ''; 
        if (!data) return;

        // 1. PROJECT OBJECT TOP-CENTER DIRECTLY TO SCREEN SPACE
        // Local center point is (0,0) due to origin:center
        // We find the world coordinates using the FULL viewport matrix (includes Zoom/Group/ActiveSelection)
        const vMatrix = obj.calcViewportMatrix();
        
        // Find center top edge in world space
        const localTopCenter = { x: 0, y: -(obj.height / 2) };
        const screenPos = fabric.util.transformPoint(localTopCenter, vMatrix);

        // 2. INDUSTRIAL STYLING
        const zoom = this.canvas.getZoom();
        const fontSize = Math.max(13, 14 * Math.sqrt(zoom)); 
        
        ctx.save();
        ctx.setTransform(1, 0, 0, 1, 0, 0); // Work in raw device pixels

        ctx.font = `bold ${fontSize}px "Arial Black", Arial, sans-serif`;
        const textWidth = ctx.measureText(data).width;
        
        const badgeW = textWidth + 24;
        const badgeH = fontSize + 14;
        
        const x = screenPos.x - (badgeW / 2);
        const y = screenPos.y - badgeH - 14; // Precise floating gap

        // 3. RENDER HEAVY-DUTY BADGE
        ctx.shadowColor = 'rgba(0, 0, 0, 0.5)';
        ctx.shadowBlur = 15;
        ctx.shadowOffsetY = 5;

        // Dynamic High-Contrast Style
        ctx.fillStyle = '#1a73e8'; // Modern Blue
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = 3;

        ctx.beginPath();
        if (ctx.roundRect) {
            ctx.roundRect(x, y, badgeW, badgeH, 8);
        } else {
            ctx.rect(x, y, badgeW, badgeH);
        }
        ctx.fill();
        ctx.stroke();
        
        ctx.shadowBlur = 0;
        ctx.fillStyle = 'white';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.fillText(data, x + (badgeW / 2), y + (badgeH / 2) + 1);
        
        ctx.restore();
    }

    _bindZoomEvents() {
        this.canvas.on('mouse:wheel', (opt) => {
            const delta = opt.e.deltaY;
            let zoom = this.canvas.getZoom();
            zoom *= 0.999 ** delta;
            if (zoom > 20) zoom = 20;
            if (zoom < 0.01) zoom = 0.01;
            this.canvas.zoomToPoint({ x: opt.e.offsetX, y: opt.e.offsetY }, zoom);
            opt.e.preventDefault();
            opt.e.stopPropagation();
            this._updateZoomUI();
        });
    }

    _bindPanningEvents() {
        let isDragging = false;
        let lastPosX, lastPosY;

        this.canvas.on('mouse:down', (opt) => {
            const evt = opt.e;
            if (this.currentMode === 'hand' || evt.altKey || (window._isSpaceDown && !opt.target)) {
                isDragging = true;
                this.canvas.selection = false;
                this.canvas.defaultCursor = 'grabbing';
                lastPosX = evt.clientX;
                lastPosY = evt.clientY;
            }
        });

        this.canvas.on('mouse:move', (opt) => {
            if (isDragging) {
                const e = opt.e;
                const vpt = this.canvas.viewportTransform;
                vpt[4] += e.clientX - lastPosX;
                vpt[5] += e.clientY - lastPosY;
                this.canvas.requestRenderAll();
                lastPosX = e.clientX;
                lastPosY = e.clientY;
            }
        });

        this.canvas.on('mouse:up', () => {
            if (isDragging) {
                this.canvas.setViewportTransform(this.canvas.viewportTransform);
                isDragging = false;
                this.canvas.selection = (this.currentMode === 'select');
                this.canvas.defaultCursor = (this.currentMode === 'hand' ? 'grab' : 'default');
            }
        });

        window._isSpaceDown = false;
        window.addEventListener('keydown', (e) => {
            if (e.code === 'Space' && !['INPUT', 'TEXTAREA'].includes(document.activeElement.tagName)) {
                window._isSpaceDown = true;
                if (this.currentMode === 'select') this.canvas.defaultCursor = 'grab';
            }
        });
        window.addEventListener('keyup', (e) => {
            if (e.code === 'Space') {
                window._isSpaceDown = false;
                if (this.currentMode === 'select') this.canvas.defaultCursor = 'default';
            }
        });
    }

    setMode(mode) {
        this.currentMode = mode;
        if (mode === 'hand') {
            this.canvas.selection = false;
            this.canvas.defaultCursor = 'grab';
            this.canvas.discardActiveObject();
            this.canvas.requestRenderAll();
        } else {
            this.canvas.selection = true;
            this.canvas.defaultCursor = 'default';
        }
    }

    _updateZoomUI() {
        const span = document.getElementById('zoom-level');
        if (span) span.innerText = Math.round(this.canvas.getZoom() * 100) + '%';
    }

    zoomIn() { 
        this.canvas.setZoom(this.canvas.getZoom() * 1.1); 
        this._updateZoomUI(); 
    }
    zoomOut() { 
        this.canvas.setZoom(this.canvas.getZoom() * 0.9); 
        this._updateZoomUI(); 
    }

    _renderGrid() {
        const dpi = this.config.dpi;
        const gridStep = 5 * dpi; 
        
        const canvas = document.createElement('canvas');
        canvas.width = gridStep;
        canvas.height = gridStep;
        const ctx = canvas.getContext('2d');
        
        ctx.strokeStyle = '#f0f0f0';
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, gridStep);
        ctx.lineTo(0, 0);
        ctx.lineTo(gridStep, 0);
        ctx.stroke();

        this.canvas.setBackgroundColor(new fabric.Pattern({
            source: canvas,
            repeat: 'repeat'
        }), () => this.canvas.renderAll());
    }

    setBackgroundImage(file) {
        if (!file) return;
        const reader = new FileReader();
        reader.onload = (e) => {
            const imgObj = new Image();
            imgObj.src = e.target.result;
            imgObj.onload = () => {
                const imgInstance = new fabric.Image(imgObj);
                const scale = this.canvas.width / imgInstance.width;
                imgInstance.set({
                    left: 0, top: 0, scaleX: scale, scaleY: scale,
                    opacity: 0.3, selectable: false, evented: false,
                    hasControls: false, name: 'background-ghost'
                });
                this.canvas.getObjects().forEach(o => {
                    if (o.name === 'background-ghost') this.canvas.remove(o);
                });
                this.canvas.add(imgInstance);
                this.canvas.sendToBack(imgInstance);
                this.canvas.requestRenderAll();
            }
        };
        reader.readAsDataURL(file);
    }

    addToCanvas(obj) {
        this.canvas.add(obj);
        this.canvas.setActiveObject(obj);
        this.canvas.requestRenderAll();
    }

    setOnSelectionChange(callback) {
        this.onSelectionCallback = callback;
    }

    render() {
        this.canvas.requestRenderAll();
    }

    // --- Delegate Methods to Modules ---

    async addElement(type, props) { return ElementFactory.addElement(this, type, props); }
    importElement(el) { return ElementFactory.importElement(this, el); }
    
    // Legacy mapping
    addRect() { this.addElement('rect'); }
    addText() { this.addElement('text'); }
    addBarcodePlaceholder() { this.addElement('barcode'); }

    refreshBarcode(obj, composite) { return BarcodeEngine.refreshBarcode(this, obj, composite); }
    
    checkBoundaries() { return Validator.checkBoundaries(this); }
    
    toggleDataPreview() { return DataMapper.toggleDataPreview(this); }
    applyDataRecord(row) { return DataMapper.applyDataRecord(this, row); }
    
    align(type) { AlignmentTools.align(this, type); }
    distribute(type) { AlignmentTools.distribute(this, type); }
    
    saveHistory() { this.historyManager.save(); }
    undo() { this.historyManager.undo(); }
    redo() { this.historyManager.redo(); }
    
    exportJson() { return ProjectManager.exportJson(this); }
    saveProject() { console.log('>>> Save button clicked: invoking ProjectManager.saveProject'); ProjectManager.saveProject(this); }
    loadProject(file) { ProjectManager.loadProject(this, file); }
    loadProjectFromData(data) { ProjectManager.loadProjectFromData(this, data); }
    exportImage() { ProjectManager.exportImage(this); }
    generateBatchPDF(opts) { return ProjectManager.generateBatchPDF(this, opts); }
    autoSaveDraft() { 
        if (this._draftTimer) clearTimeout(this._draftTimer);
        this._draftTimer = setTimeout(() => {
            console.log('>>> Auto-save draft triggered (silent)'); 
            ProjectManager.saveDraft(this); 
        }, 3000); // Wait for 3 seconds of inactivity before saving
    } 

    
    copy() {
        this.canvas.getActiveObject()?.clone((cloned) => {
            this._clipboard = cloned;
        }, ['atomType', 'barcodeData', 'sourceMode', 'variableName', 'counterStart', 'counterStep', 'counterPadding', 'dateFormat']);
    }

    paste() {
        if (!this._clipboard) return;
        this._clipboard.clone((cloned) => {
            this.canvas.discardActiveObject();
            cloned.set({
                left: cloned.left + 20,
                top: cloned.top + 20,
                evented: true,
            });
            if (cloned.type === 'activeSelection') {
                cloned.canvas = this.canvas;
                cloned.forEachObject((obj) => this.canvas.add(obj));
                cloned.setCoords();
            } else {
                this.canvas.add(cloned);
            }
            this._clipboard.top += 20;
            this._clipboard.left += 20;
            this.canvas.setActiveObject(cloned);
            this.canvas.requestRenderAll();
            this.saveHistory();
        }, ['atomType', 'barcodeData', 'sourceMode', 'variableName', 'counterStart', 'counterStep', 'counterPadding', 'dateFormat']);
    }
}
