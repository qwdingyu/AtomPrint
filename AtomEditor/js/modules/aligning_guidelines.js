/**
 * Fabric.js Aligning Guidelines (Refined)
 * Optimised for precision and visual clarity.
 */
export function initAligningGuidelines(canvas) {
    if (!canvas) return;

    let ctx = canvas.getSelectionContext(),
        aligningLineOffset = 5,
        aligningLineCap = 3,
        aligningLineWidth = 1,
        aligningLineColor = 'rgba(0, 122, 204, 0.8)',
        viewportTransform,
        zoom = 1;

    function drawLine(x1, y1, x2, y2) {
        ctx.save();
        ctx.lineWidth = aligningLineWidth;
        ctx.strokeStyle = aligningLineColor;
        ctx.beginPath();
        
        // Correct transform: screen = canvas * zoom + offset
        const p1 = fabric.util.transformPoint(new fabric.Point(x1, y1), viewportTransform);
        const p2 = fabric.util.transformPoint(new fabric.Point(x2, y2), viewportTransform);
        
        ctx.moveTo(Math.round(p1.x) + 0.5, Math.round(p1.y) + 0.5);
        ctx.lineTo(Math.round(p2.x) + 0.5, Math.round(p2.y) + 0.5);
        ctx.stroke();
        ctx.restore();
    }

    function isInRange(v1, v2) {
        return Math.abs(v1 - v2) <= aligningLineOffset;
    }

    let verticalLines = [],
        horizontalLines = [];

    canvas.on('mouse:down', function () {
        viewportTransform = canvas.viewportTransform;
        zoom = canvas.getZoom();
    });

    canvas.on('object:moving', function (e) {
        let activeObject = e.target;
        if (!activeObject) return;

        let canvasObjects = canvas.getObjects().filter(obj => 
            obj !== activeObject && 
            obj.name !== 'background-ghost' && 
            obj.selectable
        );

        let activeBounds = activeObject.getBoundingRect(true);
        let activeCenter = activeObject.getCenterPoint();
        
        // Correct for viewport: getBoundingRect(true) gives canvas coords
        let activeLeft = activeCenter.x;
        let activeTop = activeCenter.y;
        let aW = activeBounds.width / zoom;
        let aH = activeBounds.height / zoom;

        verticalLines.length = horizontalLines.length = 0;
        viewportTransform = canvas.viewportTransform;

        let snappedV = false, snappedH = false;

        for (let i = canvasObjects.length; i--; ) {
            let obj = canvasObjects[i];
            let objCenter = obj.getCenterPoint();
            let objBounds = obj.getBoundingRect(true);
            let oW = objBounds.width / zoom;
            let oH = objBounds.height / zoom;

            // --- Vertical Snapping (X Axis) ---
            if (!snappedV) {
                const points = [
                    { a: activeLeft, o: objCenter.x, type: 'center' },
                    { a: activeLeft - aW/2, o: objCenter.x - oW/2, type: 'left' },
                    { a: activeLeft + aW/2, o: objCenter.x + oW/2, type: 'right' },
                    { a: activeLeft - aW/2, o: objCenter.x + oW/2, type: 'left-right' },
                    { a: activeLeft + aW/2, o: objCenter.x - oW/2, type: 'right-left' }
                ];

                for (let pt of points) {
                    if (isInRange(pt.a, pt.o)) {
                        snappedV = true;
                        let snapX = pt.o;
                        if (pt.type === 'left') snapX += aW/2;
                        else if (pt.type === 'right') snapX -= aW/2;
                        else if (pt.type === 'left-right') snapX += aW/2;
                        else if (pt.type === 'right-left') snapX -= aW/2;

                        activeObject.set('left', snapX);
                        activeObject.setPositionByOrigin(new fabric.Point(snapX, activeObject.getCenterPoint().y), 'center', 'center');
                        
                        verticalLines.push({
                            x: pt.o,
                            y1: Math.min(objCenter.y - oH/2, activeCenter.y - aH/2) - aligningLineCap,
                            y2: Math.max(objCenter.y + oH/2, activeCenter.y + aH/2) + aligningLineCap
                        });
                        break; 
                    }
                }
            }

            // --- Horizontal Snapping (Y Axis) ---
            if (!snappedH) {
                const points = [
                    { a: activeTop, o: objCenter.y, type: 'center' },
                    { a: activeTop - aH/2, o: objCenter.y - oH/2, type: 'top' },
                    { a: activeTop + aH/2, o: objCenter.y + oH/2, type: 'bottom' },
                    { a: activeTop - aH/2, o: objCenter.y + oH/2, type: 'top-bottom' },
                    { a: activeTop + aH/2, o: objCenter.y - oH/2, type: 'bottom-top' }
                ];

                for (let pt of points) {
                    if (isInRange(pt.a, pt.o)) {
                        snappedH = true;
                        let snapY = pt.o;
                        if (pt.type === 'top') snapY += aH/2;
                        else if (pt.type === 'bottom') snapY -= aH/2;
                        else if (pt.type === 'top-bottom') snapY += aH/2;
                        else if (pt.type === 'bottom-top') snapY -= aH/2;

                        activeObject.setPositionByOrigin(new fabric.Point(activeObject.getCenterPoint().x, snapY), 'center', 'center');
                        
                        horizontalLines.push({
                            y: pt.o,
                            x1: Math.min(objCenter.x - oW/2, activeCenter.x - aW/2) - aligningLineCap,
                            x2: Math.max(objCenter.x + oW/2, activeCenter.x + aW/2) + aligningLineCap
                        });
                        break;
                    }
                }
            }
        }

        if (snappedV || snappedH) {
            activeObject.setCoords();
            canvas.requestRenderAll();
        }
    });

    canvas.on('before:render', () => {
        if (canvas.isExporting) return; // Skip designer helpers during export
        if (canvas.contextTop) {
            canvas.clearContext(canvas.contextTop);
        }
    });

    canvas.on('after:render', () => {
        for (let i = verticalLines.length; i--; ) {
            drawLine(
                verticalLines[i].x, verticalLines[i].y1, 
                verticalLines[i].x, verticalLines[i].y2
            );
        }
        for (let j = horizontalLines.length; j--; ) {
            drawLine(
                horizontalLines[j].x1, horizontalLines[j].y, 
                horizontalLines[j].x2, horizontalLines[j].y
            );
        }
    });

    canvas.on('mouse:up', () => {
        verticalLines.length = horizontalLines.length = 0;
        canvas.renderAll();
    });
}
