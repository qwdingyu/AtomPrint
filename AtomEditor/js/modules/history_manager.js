/**
 * AtomPrint Canvas - History Manager
 * Handles Undo/Redo stacks and State persistence
 */

export class HistoryManager {
    constructor(manager) {
        this.manager = manager;
        this.stack = [];
        this.index = -1;
        this.isProcessing = false;
        this.maxStates = 50;
    }

    save() {
        if (this.isProcessing) return;
        
        // Define serialize properties
        const props = [
            'atomType', 'barcodeData', 'sourceMode', 'variableName', 
            'counterStart', 'counterStep', 'counterPadding', 'dateFormat',
            'dataPrefix', 'dataSuffix', 'showInterpretation', 'inverse'
        ];

        const state = JSON.stringify(this.manager.canvas.toJSON(props));
        
        // Truncate stack if we are in the middle
        if (this.index < this.stack.length - 1) {
            this.stack = this.stack.slice(0, this.index + 1);
        }
        
        this.stack.push(state);
        this.index++;
        
        // Limit stack size
        if (this.stack.length > this.maxStates) {
            this.stack.shift();
            this.index--;
        }

        // Trigger auto-save
        this.manager.autoSaveDraft();
    }

    undo() {
        if (this.index <= 0) return;
        this.index--;
        this._load(this.stack[this.index]);
    }

    redo() {
        if (this.index >= this.stack.length - 1) return;
        this.index++;
        this._load(this.stack[this.index]);
    }

    _load(state) {
        this.isProcessing = true;
        this.manager.canvas.loadFromJSON(state, () => {
            this.manager.canvas.requestRenderAll();
            this.isProcessing = false;
            // Notify selection cleared
            if (this.manager.onSelectionCallback) this.manager.onSelectionCallback(null);
        });
    }
}
