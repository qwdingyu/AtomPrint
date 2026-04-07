/**
 * AtomPrint Canvas - Project Management Module
 * Handles loading, saving, and exporting project files and images.
 */

export const ProjectManager = {
    /**
     * Export current state to clean JSON
     */
    exportJson(manager) {
        const exportObj = {
            width: manager.config.width,
            height: manager.config.height,
            dpi: Math.round(manager.config.dpi * 25.4),
            unit: 'mm',
            elements: []
        };

        manager.canvas.getObjects().forEach(obj => {
            if (obj === manager.canvas.backgroundImage || obj.name === 'background-ghost' || obj.name === 'grid-layer') return;

            const dpi = manager.config.dpi;
            const objScalingX = obj.scaleX || 1;
            const objScalingY = obj.scaleY || 1;
            const center = obj.getCenterPoint();
            
            const el = {
                type: obj.atomType || obj.type,
                x: parseFloat((center.x / dpi).toFixed(2)),
                y: parseFloat((center.y / dpi).toFixed(2)),
                width: parseFloat(((obj.width * objScalingX) / dpi).toFixed(2)),
                height: parseFloat(((obj.height * objScalingY) / dpi).toFixed(2)),
                rotation: obj.angle
            };

            if (obj.type === 'textbox' || obj.type === 'text') {
                el.text = obj.text;
                // Convert pixels back to pt: pixels / (dpm * 25.4 / 72)
                const pointSize = obj.fontSize / (dpi * 25.4 / 72);
                el.fontSize = parseFloat(pointSize.toFixed(1)); 
                el.fontWeight = obj.fontWeight || 'normal';
                el.fontFamily = obj.fontFamily || 'Arial';
                el.Inverse = obj.inverse || false;
            } else if (obj.type === 'rect') {
                el.Inverse = obj.inverse || false;
                el.LineWeight = obj.strokeWidth;
            } else if (obj.type === 'circle') {
                el.radius = parseFloat(((obj.radius * objScalingX) / dpi).toFixed(2));
                el.width = el.radius * 2;
                el.height = el.radius * 2;
            } else if (obj.type === 'image') {
                el.content = obj.getSrc();
            } else if (el.type === 'barcode' || el.type === 'qrcode' || el.type === 'datamatrix') {
                el.barcodeData = obj.barcodeData || '';
                el.showInterpretation = obj.showInterpretation ?? false;
                el.inverse = obj.inverse ?? false;
                el.dataPrefix = obj.dataPrefix || '';
                el.dataSuffix = obj.dataSuffix || '';
            }

            if (obj.sourceMode && obj.sourceMode !== 'fixed') {
                el.sourceMode = obj.sourceMode;
                if (el.sourceMode === 'variable') el.variableName = obj.variableName;
                if (el.sourceMode === 'counter') {
                    el.counterStart = obj.counterStart;
                    el.counterStep = obj.counterStep;
                    el.counterPadding = obj.counterPadding;
                }
                if (el.sourceMode === 'datetime') el.dateFormat = obj.dateFormat;
            }

            exportObj.elements.push(el);
        });

        return exportObj;
    },

    /**
     * Save complete project as .atom file (download)
     */
    saveProject(manager) {
        if (!manager.canvas) return;
        
        const projectData = {
            version: "2.0",
            appName: "AtomPrint",
            timestamp: Date.now(),
            config: manager.config,
            elements: this.exportJson(manager).elements
        };

        const blob = new Blob([JSON.stringify(projectData, null, 2)], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `Project_${Date.now()}.atom`;
        a.click();
    },

    /**
     * [SILENT PERSISTENCE] Auto-save draft
     */
    saveDraft(manager) {
        if (!manager.canvas) return;
        const draftData = {
            appName: "AtomPrint",
            config: manager.config,
            elements: this.exportJson(manager).elements
        };
        try {
            localStorage.setItem('atomprint_draft', JSON.stringify(draftData));
        } catch (e) {
            console.error('>>> Failed to save draft:', e);
        }
    },

    /**
     * [ASSET SIDE] Load .atom project file
     */
    async loadProject(manager, file) {
        if (!file) return;
        const text = await file.text();
        this.loadProjectFromData(manager, JSON.parse(text));
    },

    /**
     * [SILENT PERSISTENCE] Clean load from physical format
     */
    async loadProjectFromData(manager, project) {
        if (!project || project.appName !== "AtomPrint") return;
        
        let dpm = project.config.dpi;
        // SMART DPI RECOGNITION:
        // If the stored value is high (e.g. 203, 300, 600), it's DPI and needs conversion to DPM.
        // If it's low (e.g. 8, 24), it's already DPM.
        if (dpm > 50) {
            dpm = dpm / 25.4;
        }
        
        const config = {
            width: project.config.width,
            height: project.config.height,
            dpi: dpm, 
            name: project.config.name || 'Loaded'
        };
        
        manager.init(config);
        
        manager.isHistoryProcessing = true;
        manager.canvas.clear();
        manager.canvas.backgroundColor = '#ffffff';

        const elements = project.elements || [];
        for (const el of elements) {
            manager.importElement(el);
        }
        
        manager.canvas.requestRenderAll();
        manager.isHistoryProcessing = false;
        manager.saveHistory();
    },

    /**
     * Export current canvas as high-res Image
     */
    exportImage(manager) {
        if (!manager.canvas) return;
        
        const dataURL = manager.canvas.toDataURL({
            format: 'png',
            quality: 1,
            multiplier: 4 
        });
        
        const link = document.createElement('a');
        link.download = `AtomPrint_Export_${Date.now()}.png`;
        link.href = dataURL;
        link.click();
    },

    /**
     * Batch PDF Generation Engine
     */
    async generateBatchPDF(manager, options) {
        const { records, mode, rangeType } = options;
        const { width, height } = manager.config; 
        
        const jsPDFLib = window.jspdf ? window.jspdf.jsPDF : null;
        if (!jsPDFLib) throw new Error("jsPDF library not found.");

        const pdf = (mode === 'roll') 
            ? new jsPDFLib({ orientation: width > height ? 'l' : 'p', unit: 'mm', format: [width, height] })
            : new jsPDFLib({ orientation: 'p', unit: 'mm', format: 'a4' });

        manager.isExporting = true;
        if (manager.canvas) manager.canvas.isExporting = true;
        
        // [SANDBOX] Save user state to restore later
        const originalZoom = manager.canvas.getZoom();
        const originalVpt = manager.canvas.viewportTransform.slice();
        const originalBG = manager.canvas.backgroundColor;
        
        // Force Clean Slate for Export
        manager.canvas.setZoom(1);
        manager.canvas.viewportTransform = [1, 0, 0, 1, 0, 0];
        manager.canvas.setBackgroundColor('#ffffff', () => {}); // No Grid in Print!

        const margin = 5, a4W = 210, a4H = 297;
        let curX = margin, curY = margin;

        try {
            for (let i = 0; i < records.length; i++) {
                if (rangeType === 'all') {
                    await manager.applyDataRecord(records[i]);
                } else if (rangeType === 'count') {
                    const objects = manager.canvas.getObjects();
                    for (const o of objects) {
                        if (o.sourceMode === 'counter') {
                            const val = (parseInt(o.counterStart) || 1) + (i * (parseInt(o.counterStep) || 1));
                            const padded = val.toString().padStart(parseInt(o.counterPadding) || 0, '0');
                            const composite = (o.dataPrefix || '') + padded + (o.dataSuffix || '');
                            
                            if (o.type === 'textbox' || o.type === 'text') {
                                o.set('text', composite);
                            } else if (['barcode', 'qrcode', 'datamatrix'].includes(o.atomType)) {
                                await manager.refreshBarcode(o, composite);
                            }
                        }
                    }
                }
                
                // 2. Cooldown for rendering
                await new Promise(r => {
                    manager.canvas.requestRenderAll();
                    setTimeout(r, 200); 
                });

                // 3. Capture
                const dataURL = manager.canvas.toDataURL({ format: 'jpeg', multiplier: 2, quality: 0.9 });

                // 4. PDF Place
                if (mode === 'roll') {
                    if (i > 0) pdf.addPage([width, height], width > height ? 'l' : 'p');
                    pdf.addImage(dataURL, 'JPEG', 0, 0, width, height);
                } else {
                    if (curX + width > a4W - margin) { curX = margin; curY += height + 1; }
                    if (curY + height > a4H - margin) { pdf.addPage(); curX = margin; curY = margin; }
                    pdf.addImage(dataURL, 'JPEG', curX, curY, width, height);
                    curX += width + 1;
                }
            }
            pdf.save(`AtomPrint_Batch_${Date.now()}.pdf`);
        } finally {
            manager.isExporting = false;
            if (manager.canvas) {
                manager.canvas.isExporting = false;
                // [RESTORE] Restore user view
                manager.canvas.setZoom(originalZoom);
                manager.canvas.viewportTransform = originalVpt;
                manager.canvas.setBackgroundColor(originalBG, () => {
                    manager.canvas.requestRenderAll();
                });
            }
        }
    }
};
