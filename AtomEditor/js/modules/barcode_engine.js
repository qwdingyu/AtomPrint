/**
 * AtomPrint Canvas - Barcode Engine
 * Handles complex barcode rendering, scaling, and specific drawing logic using BWIP-JS.
 */

export const BarcodeEngine = {
    refreshBarcode(manager, obj, compositeData = null) {
        return new Promise(async (resolve) => {
            if (!obj || !window.bwipjs) return resolve();

            const type = obj.atomType;
            const data = compositeData || obj.barcodeData || "12345678";
            const bcidMap = { 'barcode': 'code128', 'qrcode': 'qrcode', 'datamatrix': 'datamatrix' };
            const bcid = bcidMap[type] || 'code128';

            try {
                const tempCanvas = document.createElement('canvas');
                const renderScale = (manager.config && manager.config.dpi > 10) ? Math.ceil(manager.config.dpi / 4) : 4; 
                
                const opts = {
                    bcid: bcid,
                    text: data,
                    scale: renderScale,
                    includetext: false,
                    padding: 0
                };
                if (obj.inverse) {
                    opts.barcolor = 'ffffff';
                    opts.backgroundcolor = '000000';
                }
                // Generate a very tall barcode initially to ensure stretch quality is 100% sharp
                if (type === 'barcode') opts.height = 100;

                await window.bwipjs.toCanvas(tempCanvas, opts);
                const imgData = tempCanvas.toDataURL();

                fabric.Image.fromURL(imgData, (img) => {
                    const W = obj.width;
                    const H = obj.height;
                    const dpm = (manager.config && manager.config.dpi) || 8;
                    const showText = !!obj.showInterpretation && type === 'barcode';

                    // 1. Text Properties (Arial Black for maximum visibility)
                    const fontSize = Math.max(10, Math.min(13 * Math.sqrt(dpm / 8), 24));
                    const textLabelPadding = 3;
                    const reservedTextSpace = showText ? (fontSize + textLabelPadding) : 0;

                    // 2. Stretching Logic (Pixel-Perfect Fill)
                    const imgW = W;
                    const imgH = H - reservedTextSpace;

                    img.set({
                        originX: 'center',
                        originY: 'top',
                        left: 0,
                        top: -(H/2),
                        selectable: false
                    });
                    
                    // Force non-uniform scaling to ELIMINATE black gaps
                    img.scaleX = imgW / img.width;
                    img.scaleY = imgH / img.height;

                    // 3. Container Management
                    const placeholder = obj._objects[0];
                    if (placeholder) {
                        placeholder.set({
                            width: W, height: H,
                            left: 0, top: 0,
                            fill: obj.inverse ? 'black' : 'transparent',
                            strokeWidth: 0, stroke: null
                        });
                    }

                    // 4. Update image
                    obj.remove(obj._objects[1]);
                    obj.insertAt(img, 1);

                    // 5. Human Readable Layer (Refined Positioning & High Contrast)
                    const textObj = obj._objects[2];
                    if (textObj) {
                        const isInv = !!obj.inverse;
                        textObj.set({
                            text: data,
                            fontSize: Math.max(12, fontSize), // Ensure minimum visibility
                            fontFamily: '"Arial Black", Arial, sans-serif',
                            fontWeight: '900',
                            fill: isInv ? '#ffffff' : '#000000',
                            stroke: isInv ? '#ffffff' : null, // Add thickness in white mode
                            strokeWidth: isInv ? 0.5 : 0,
                            originX: 'center',
                            originY: 'bottom',
                            left: 0,
                            top: H/2 - 2, // 2px margin from bottom
                            visible: showText
                        });
                    }

                    // 6. Lock Boundaries
                    obj.set({ width: W, height: H });
                    obj.setCoords();
                    manager.canvas.requestRenderAll();
                    resolve(); 
                });
            } catch (e) {
                console.error("[BarcodeRender] Failed:", e);
                resolve(); 
            }
        });
    }
};
