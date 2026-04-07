/**
 * AtomEditor Core Logic
 * Based on Fabric.js v5.3
 */

const Editor = {
    canvas: null,
    // Config: 203 DPI (8 dots/mm)
    DPI: 8, 
    
    init: function(canvasId, widthMm, heightMm) {
        const widthPx = widthMm * this.DPI;
        const heightPx = heightMm * this.DPI;

        this.canvas = new fabric.Canvas(canvasId, {
            width: widthPx,
            height: heightPx,
            backgroundColor: '#ffffff',
            preserveObjectStacking: true
        });

        this.bindEvents();
        this.renderGrid();
        
        console.log(`[AtomEditor] Initialized canvas: ${widthMm}mm x ${heightMm}mm (${widthPx}px x ${heightPx}px)`);
    },

    bindEvents: function() {
        const _self = this;
        
        // Update Properties Panel on Selection
        this.canvas.on('selection:created', (e) => _self.onSelection(e.selected[0]));
        this.canvas.on('selection:updated', (e) => _self.onSelection(e.selected[0]));
        this.canvas.on('selection:cleared', () => _self.onSelection(null));
        
        // Key bindings (Delete)
        document.addEventListener('keydown', (e) => {
            if (e.key === 'Delete' || e.key === 'Backspace') {
                // Check if not editing text
                if (_self.canvas.getActiveObject() && !_self.canvas.getActiveObject().isEditing) {
                    _self.canvas.remove(_self.canvas.getActiveObject());
                    _self.canvas.requestRenderAll();
                }
            }
        });
    },

    addRect: function() {
        const rect = new fabric.Rect({
            left: 50,
            top: 50,
            width: 100,
            height: 100,
            fill: 'transparent',
            stroke: 'black',
            strokeWidth: 2
        });
        this.canvas.add(rect);
        this.canvas.setActiveObject(rect);
    },

    addText: function() {
        const text = new fabric.Textbox('Sample Text', {
            left: 50,
            top: 50,
            fontSize: 24, // approx 3mm
            fontFamily: 'Arial',
            fill: 'black'
        });
        this.canvas.add(text);
        this.canvas.setActiveObject(text);
    },
    
    addBarcodePlaceholder: function() {
        const group = new fabric.Group([
            new fabric.Rect({
                width: 200,
                height: 60,
                fill: '#eeeeee',
                stroke: '#333',
                strokeWidth: 1
            }),
            new fabric.Text('||| Barcode |||', {
                fontSize: 16,
                originX: 'center',
                originY: 'center',
                left: 100,
                top: 30
            })
        ], {
            left: 50,
            top: 50
        });
        
        // Add custom property to identify type
        group.set('atomType', 'barcode');
        
        this.canvas.add(group);
        this.canvas.setActiveObject(group);
    },

    onSelection: function(obj) {
        const propPanel = document.getElementById('prop-content');
        if (!obj) {
            propPanel.innerHTML = '<div style="color:#666;text-align:center;margin-top:20px">No Selection</div>';
            return;
        }

        let html = '';
        
        // Common Properties
        html += this.createPropInput('X (px)', obj.left, 'left');
        html += this.createPropInput('Y (px)', obj.top, 'top');
        html += this.createPropInput('Width', obj.width * obj.scaleX, 'width'); // approximate
        html += this.createPropInput('Height', obj.height * obj.scaleY, 'height');

        // Text Properties
        if (obj.type === 'textbox' || obj.type === 'text') {
             html += this.createPropInput('Content', obj.text, 'text', 'text');
             html += this.createPropInput('Font Size', obj.fontSize, 'fontSize');
        }

        propPanel.innerHTML = html;

        // Bind inputs
        const inputs = propPanel.querySelectorAll('.prop-input');
        inputs.forEach(input => {
            input.addEventListener('change', (e) => {
                const key = e.target.dataset.key;
                let val = e.target.value;
                
                if (key === 'width' || key === 'height') {
                     // Scaling logic is complex, skipping for MVP
                     return; 
                }
                
                if (e.target.type === 'number') val = parseFloat(val);
                
                obj.set(key, val);
                obj.setCoords();
                this.canvas.requestRenderAll();
            });
        });
    },

    createPropInput: function(label, value, key, type='number') {
        const safeValue = (typeof value === 'number') ? Math.round(value) : value;
        return `
            <div class="prop-group">
                <span class="prop-label">${label}</span>
                <input class="prop-input" type="${type}" value="${safeValue}" data-key="${key}">
            </div>
        `;
    },

    loadBackground: function(file) {
        if (!file) return;
        const reader = new FileReader();
        reader.onload = (e) => {
            const imgObj = new Image();
            imgObj.src = e.target.result;
            imgObj.onload = () => {
                const imgInstance = new fabric.Image(imgObj);
                // Auto scale to fit width
                const scale = this.canvas.width / imgInstance.width;
                imgInstance.set({
                    scaleX: scale,
                    scaleY: scale,
                    opacity: 0.5,
                    selectable: false,
                    evented: false
                });
                this.canvas.add(imgInstance);
                this.canvas.sendToBack(imgInstance);
            }
        };
        reader.readAsDataURL(file);
    },

    renderGrid: function() {
        // Optional: Draw grid lines
    },

    exportJson: function() {
        // Simplified JSON export
        const exportObj = {
            width: this.canvas.width / this.DPI, // back to mm
            height: this.canvas.height / this.DPI,
            elements: []
        };

        this.canvas.getObjects().forEach(obj => {
            if (obj === this.canvas.backgroundImage) return;
            
            const el = {
                type: obj.atomType || obj.type,
                x: obj.left / this.DPI,
                y: obj.top / this.DPI,
                rotation: obj.angle
            };

            if (obj.type === 'textbox' || obj.type === 'text') {
                el.content = obj.text;
                el.fontSize = obj.fontSize; // pt? need conversion
            } else if (obj.type === 'rect') {
                el.width = (obj.width * obj.scaleX) / this.DPI;
                el.height = (obj.height * obj.scaleY) / this.DPI;
            } else if (obj.type === 'group') {
                // Barcode placeholder
                el.type = 'barcode';
                el.width = (obj.width * obj.scaleX) / this.DPI;
                el.height = (obj.height * obj.scaleY) / this.DPI;
            }

            exportObj.elements.push(el);
        });

        console.log(JSON.stringify(exportObj, null, 2));
        alert('JSON Exported to Console (Developer Check)');
        return exportObj;
    }
};
