/**
 * AtomPrint Canvas - Data Mapper
 * Handles Variable Data Mapping (VDP) and Preview Toggling
 */

import { BarcodeEngine } from './barcode_engine.js';

export const DataMapper = {
    toggleDataPreview(manager) {
        manager.isPreviewData = !manager.isPreviewData;
        
        // Run validation ONCE before toggling visuals
        if (manager.isPreviewData) {
            manager.checkBoundaries();
        }

        manager.canvas.getObjects().forEach(obj => {
            const mode = obj.sourceMode || 'fixed';
            if (mode === 'fixed' && !obj.atomType) return; // Skip non-variable items

            if (obj.type === 'textbox' || obj.type === 'text') {
                if (manager.isPreviewData) {
                    obj._templateContent = obj.text; 
                    // Use sampleValue if present, else fallback to text
                    // If sampleValue causes overflow, we'll see it in validation
                    const val = (obj.sampleValue !== undefined) ? obj.sampleValue : obj.text;
                    obj.set('text', val);
                } else {
                    obj.set('text', obj._templateContent || obj.text);
                }
            } else if (['barcode', 'qrcode', 'datamatrix'].includes(obj.atomType)) {
                if (manager.isPreviewData) {
                    obj._originalBarcodeData = obj.barcodeData;
                    obj.set('barcodeData', obj.sampleValue || obj.barcodeData);
                } else {
                    obj.set('barcodeData', obj._originalBarcodeData || obj.barcodeData);
                }
                BarcodeEngine.refreshBarcode(manager, obj);
            }
        });

        manager.canvas.requestRenderAll();
        // Recalculate Badges
        manager.canvas.getObjects().forEach(o => {
            if (['barcode','qrcode','datamatrix'].includes(o.atomType)) {
                manager.drawInterpretationBadge(o);
            }
        });

        return manager.isPreviewData;
    },

    async applyDataRecord(manager, row) {
        if (!row) return;
        
        console.log(`[CanvasManager] Mapping record:`, row);
        const objects = manager.canvas.getObjects();
        let matchCount = 0;

        for (const obj of objects) {
            // Priority: variableName > name (if name matches a column)
            const mapKey = obj.variableName || obj.name;
            if (!mapKey) continue;

            const prefix = obj.dataPrefix || '';
            const suffix = obj.dataSuffix || '';

            // Robust key matching (Case-insensitive support)
            const targetKey = Object.keys(row).find(k => k.toLowerCase() === mapKey.toLowerCase());

            if (targetKey) {
                const val = (row[targetKey] !== undefined && row[targetKey] !== null) ? String(row[targetKey]) : '';
                const composite = prefix + val + suffix;
                
                obj.sampleValue = val;
                if (obj.type === 'textbox' || obj.type === 'text') {
                    obj.set('text', composite);
                } else if (['barcode', 'qrcode', 'datamatrix'].includes(obj.atomType)) {
                    obj.set('barcodeData', val);
                    await BarcodeEngine.refreshBarcode(manager, obj, composite);
                }
                matchCount++;
            }
        }
        
        manager.canvas.requestRenderAll();
        return matchCount;
    }
};
