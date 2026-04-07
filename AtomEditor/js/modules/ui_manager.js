import { ControlRegistry } from './common_registry.js';

/**
 * UIManager (v2.0 Architecture)
 * Logic-independent properties rendering driven by ControlRegistry Schemas
 */
export class UIManager {
    constructor(canvasManager) {
        this.canvasManager = canvasManager;
        this.propContainer = document.getElementById('prop-content');
        this.bindGlobalEvents();
        window.addEventListener('atom:notification', (e) => {
            UIManager.showNotification(e.detail.message, e.detail.type);
        });
    }

    bindGlobalEvents() {
        document.querySelectorAll('.tool-btn').forEach(btn => {
            btn.addEventListener('click', (e) => {
                document.querySelectorAll('.tool-btn').forEach(b => b.classList.remove('active'));
                e.currentTarget.classList.add('active');
            });
        });
    }

    /**
     * Show a global toast notification
     */
    static showNotification(message, type = 'info') {
        const container = document.getElementById('notification-container');
        if (!container) return;

        const toast = document.createElement('div');
        toast.className = `toast ${type}`;
        toast.innerHTML = `<span>${message}</span>`;
        container.appendChild(toast);

        setTimeout(() => {
            toast.style.opacity = '0';
            toast.style.transform = 'translateX(20px)';
            toast.style.transition = 'all 0.5s ease-out';
            setTimeout(() => toast.remove(), 500);
        }, 3000);
    }

    /**
     * Component-driven Property Panel Rendering
     */
    updatePropertiesPanel(obj) {
        if (!obj) {
            this.propContainer.innerHTML = '<div class="empty-state">No Element Selected</div>';
            return;
        }

        let type = obj.atomType || obj.type;
        
        // Handle Multiple Selection
        if (type === 'activeSelection') {
            const count = obj.getObjects().length;
            this.propContainer.innerHTML = `
                <div class="prop-section-title">Selection Group</div>
                <div class="info-box" style="margin-bottom:15px">
                    Multiple objects selected (${count}). Use toolbar actions for batch alignment.
                </div>
                <div class="prop-group">
                    <label class="prop-label">X Group</label>
                    <input class="prop-input" type="number" value="${(obj.left / this.canvasManager.config.dpi).toFixed(1)}" data-key="left">
                </div>
                <div class="prop-group">
                    <label class="prop-label">Y Group</label>
                    <input class="prop-input" type="number" value="${(obj.top / this.canvasManager.config.dpi).toFixed(1)}" data-key="top">
                </div>
            `;
            this._bindInputEvents(obj);
            return;
        }

        const controlDef = ControlRegistry.controls[type.toLowerCase()] || { schema: [] };
        
        // Merge Common + Specific Schema
        const fullSchema = [...ControlRegistry.commonSchema, ...(controlDef.schema || [])];
        
        let html = '';
        let currentCategory = '';

        fullSchema.forEach(item => {
            // Check condition (e.g. only show width if not locked)
            if (item.condition && !item.condition(obj)) return;

            // Header for categories
            if (item.category && item.category !== currentCategory) {
                html += `<div class="prop-section-title">${item.category}</div>`;
                currentCategory = item.category;
            }

            html += this._renderField(obj, item);
        });

        // Special additions (e.g. Symbol Picker for Text)
        if (['text', 'textbox'].includes(obj.type)) {
            html += this._renderSymbolPicker();
        }

        this.propContainer.innerHTML = html;
        this._bindInputEvents(obj);
    }

    _renderField(obj, field) {
        const value = this._getAdjustedValue(obj, field);
        const isCheckbox = field.type === 'checkbox';

        return `
            <div class="prop-group" style="${isCheckbox ? 'display:flex; align-items:center; gap:8px' : ''}">
                <label class="prop-label" style="${isCheckbox ? 'margin:0' : ''}">${field.label}</label>
                ${this._createInputTag(field, value, obj)}
            </div>
        `;
    }

    _getAdjustedValue(obj, field) {
        const dpi = this.canvasManager.config.dpi;
        
        if (field.key === 'left' || field.key === 'top') {
            // Get absolute center coordinate in canvas space
            let center = obj.getCenterPoint();
            if (obj.group) {
                // If grouped (in selection), getCenterPoint() is local. Transform to world.
                center = fabric.util.transformPoint(center, obj.group.calcTransformMatrix());
            }
            return (center[field.key === 'left' ? 'x' : 'y'] / dpi).toFixed(1);
        }
        
        const val = obj[field.key];
        if (['width', 'height', 'radius'].includes(field.key)) {
            const scaling = field.key === 'width' ? (obj.scaleX || 1) : (obj.scaleY || 1);
            return ((val * scaling) / dpi).toFixed(1);
        }
        if (field.key === 'fontSize') {
            return (val * (72 / (dpi * 25.4))).toFixed(1);
        }
        return val;
    }

    _createInputTag(field, value, obj) {
        if (field.type === 'checkbox') {
            return `<input class="prop-input" type="checkbox" ${value ? 'checked' : ''} data-key="${field.key}" style="width:auto">`;
        }
        if (field.type === 'font') {
            const fonts = ['Arial', 'Courier New', 'Georgia', 'Verdana', 'Impact'];
            return `<select class="prop-input" data-key="${field.key}" style="width:100%">
                ${fonts.map(f => `<option value="${f}" ${value === f ? 'selected' : ''}>${f}</option>`).join('')}
            </select>`;
        }
        if (field.type === 'select') {
            const options = field.options || [];
            return `<select class="prop-input" data-key="${field.key}" style="width:100%">
                ${options.map(opt => `<option value="${opt}" ${value === opt ? 'selected' : ''}>${opt}</option>`).join('')}
            </select>`;
        }
        return `<input class="prop-input" type="${field.type === 'number' ? 'number' : 'text'}" value="${value || ''}" data-key="${field.key}">`;
    }

    _renderSymbolPicker() {
        return `
            <div class="prop-section-title">Typography Tools</div>
            <div class="prop-group">
                <label class="prop-label">Insert Symbol</label>
                <select id="symbol-picker" style="width:100%; background:#333; color:#fff; border:1px solid #444">
                    <option value="">Select...</option>
                    <option value="Φ">Φ (Diameter)</option>
                    <option value="Ω">Ω (Ohm)</option>
                    <option value="µ">µ (Micro)</option>
                    <option value="℃">℃ (Celsius)</option>
                    <option value="±">± (Plus/Minus)</option>
                </select>
            </div>
        `;
    }

    _bindInputEvents(obj) {
        const inputs = this.propContainer.querySelectorAll('.prop-input');
        const dpi = this.canvasManager.config.dpi;

        // Symbol Picker Logic
        const symbolPicker = this.propContainer.querySelector('#symbol-picker');
        if (symbolPicker) {
            symbolPicker.addEventListener('change', (e) => {
                if (!e.target.value) return;
                const newText = (obj.text || '') + e.target.value;
                obj.set('text', newText);
                const textInput = this.propContainer.querySelector('input[data-key="text"]');
                if (textInput) textInput.value = newText;
                obj.setCoords();
                this.canvasManager.render();
                e.target.value = "";
            });
        }

        inputs.forEach(input => {
            const eventType = (input.tagName === 'SELECT' || input.type === 'checkbox') ? 'change' : 'input';
            input.addEventListener(eventType, (e) => {
                const key = e.target.dataset.key;
                let val = e.target.type === 'checkbox' ? e.target.checked : e.target.value;
                if (e.target.type === 'number') val = parseFloat(val);

                this._applyValue(obj, key, val, dpi);
                
                obj.setCoords();
                this.canvasManager.render();
                this.canvasManager.autoSaveDraft();

                // [CRITICAL] If sourceMode changed, we MUST refresh the panel to show/hide conditional VDP fields
                if (key === 'sourceMode') {
                    this.updatePropertiesPanel(obj);
                }
            });
        });
    }

    async _applyValue(obj, key, val, dpi) {
        if (key === 'left' || key === 'top') {
            const absPx = val * dpi;
            
            if (obj.group) {
                // To set an absolute position for a grouped object:
                // We need to convert the canvas-space coordinate to the group's local space.
                const point = {
                    x: (key === 'left') ? absPx : this._getAdjustedValue(obj, {key:'left'}) * dpi,
                    y: (key === 'top') ? absPx : this._getAdjustedValue(obj, {key:'top'}) * dpi
                };
                const inverted = fabric.util.invertTransform(obj.group.calcTransformMatrix());
                const local = fabric.util.transformPoint(point, inverted);
                obj.set(key, local[key]);
            } else {
                obj.set(key, absPx);
            }
        } 
        else if (key === 'width') {
            const targetPx = val * dpi;
            if (obj.type === 'rect') {
                obj.set({ width: targetPx, scaleX: 1 });
            } else if (['barcode','qrcode','datamatrix'].includes(obj.atomType)) {
                // IMPORTANT: In Slot Model, change PHYSICAL width of container
                obj.set({ width: targetPx, scaleX: 1 });
                await this.canvasManager.refreshBarcode(obj);
            } else {
                obj.scaleToWidth(targetPx);
            }
        }
        else if (key === 'height') {
            const targetPx = val * dpi;
            if (obj.type === 'rect') {
                obj.set({ height: targetPx, scaleY: 1 });
            } else if (['barcode','qrcode','datamatrix'].includes(obj.atomType)) {
                obj.set({ height: targetPx, scaleY: 1 });
                await this.canvasManager.refreshBarcode(obj);
            } else {
                obj.scaleToHeight(targetPx);
            }
        }
        else if (key === 'radius') {
            obj.set({ radius: val * dpi, scaleX: 1, scaleY: 1 });
        }
        else if (key === 'fontSize') {
            obj.set(key, val * (dpi * 25.4 / 72));
        }
        else {
            obj.set(key, val);
        }

        // Special Post-processing
        if (['barcodeData', 'showInterpretation', 'inverse'].includes(key)) {
            if (['barcode', 'qrcode', 'datamatrix'].includes(obj.atomType)) {
                await this.canvasManager.refreshBarcode(obj);
            }
        }
    }
}
