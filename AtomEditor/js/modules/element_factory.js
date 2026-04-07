/**
 * AtomPrint Canvas - Element Factory
 * Creates proper Fabric objects with Physical Dimensions (mm -> px)
 */

import { ControlRegistry } from './common_registry.js';
import { BarcodeEngine } from './barcode_engine.js';

export const ElementFactory = {
    async addElement(manager, type, props = {}) {
        if (!manager.canvas) return;

        const control = ControlRegistry.controls[type.toLowerCase()];
        if (!control) return;

        const dpm = manager.config.dpi; 
        const defaultsMm = {
            rect: { w: 20, h: 10 },
            circle: { r: 10 },
            barcode: { w: 30, h: 10 },
            qrcode: { w: 15, h: 15 },
            datamatrix: { w: 10, h: 10 },
            text: { size: 12 }
        };
        
        let initialWidth = (defaultsMm[type]?.w || 20) * dpm;
        let initialHeight = (defaultsMm[type]?.h || 20) * dpm;
        let initialFontSize = (defaultsMm[type]?.size || 12) * (dpm * 25.4 / 72);

        const centerX = (manager.config.width * dpm) / 2;
        const centerY = (manager.config.height * dpm) / 2;

        const finalProps = { 
            left: centerX, top: centerY, 
            originX: 'center', originY: 'center',
            strokeUniform: true,
            cornerSize: Math.max(8, dpm * 0.5), 
            padding: Math.max(3, dpm * 0.2),
            width: initialWidth,
            height: initialHeight,
            fontSize: initialFontSize,
            ...props 
        };

        let obj = control.isAsync ? await control.create(fabric, finalProps) : control.create(fabric, finalProps);

        if (obj) {
            if (control.isComplex) await BarcodeEngine.refreshBarcode(manager, obj);
            manager.addToCanvas(obj);
        }
        return obj;
    },

    importElement(manager, el) {
        const dpm = manager.config.dpi;
        const type = el.type.toLowerCase();
        const control = ControlRegistry.controls[type];
        if (!control) return;

        const props = {
            left: el.x * dpm,
            top: el.y * dpm,
            width: el.width * dpm,
            height: el.height * dpm,
            radius: el.radius ? el.radius * dpm : undefined,
            fontSize: el.fontSize ? (el.fontSize * (dpm * 25.4 / 72)) : undefined,
            angle: el.rotation || 0,
            originX: 'center',
            originY: 'center',
            centeredRotation: true,
            strokeUniform: true,
            cornerSize: Math.max(8, dpm * 0.5),
            padding: Math.max(3, dpm * 0.2),
            // Custom Industrial Props
            atomType: el.atomType || el.type,
            barcodeData: el.barcodeData || el.content || '',
            showInterpretation: el.showInterpretation ?? false,
            inverse: el.inverse ?? el.Inverse ?? false,
            sourceMode: el.sourceMode || 'fixed',
            variableName: el.variableName || '',
            dataPrefix: el.dataPrefix || '',
            dataSuffix: el.dataSuffix || '',
            counterStart: el.counterStart,
            counterStep: el.counterStep,
            counterPadding: el.counterPadding,
            // Text properties
            text: el.text || '',
            fontFamily: el.fontFamily || 'Arial',
            fontWeight: el.fontWeight || 'normal'
        };

        const obj = control.create(fabric, props);
        if (obj) {
            manager.canvas.add(obj);
            if (control.isComplex) BarcodeEngine.refreshBarcode(manager, obj);
        }
    }
};
