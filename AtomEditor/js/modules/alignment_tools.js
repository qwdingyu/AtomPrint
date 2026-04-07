/**
 * AtomPrint Canvas - Alignment Tools
 * Handling alignment and distribution of canvas objects
 */

export const AlignmentTools = {
    align(manager, type) {
        const activeObject = manager.canvas.getActiveObject();
        if (!activeObject || activeObject.type !== 'activeSelection') return;

        const objects = activeObject.getObjects();
        if (objects.length < 2) return;

        // Anchor is the FIRST element selected by the user
        const anchor = manager._selectionOrder[0] || objects[0];

        // Helper to get relative edge positions regardless of originX/Y
        const getMetrics = (o) => {
            const w = o.width * o.scaleX;
            const h = o.height * o.scaleY;
            return {
                left: o.originX === 'center' ? o.left - w / 2 : o.left,
                centerX: o.originX === 'center' ? o.left : o.left + w / 2,
                right: o.originX === 'center' ? o.left + w / 2 : o.left + w,
                top: o.originY === 'center' ? o.top - h / 2 : o.top,
                centerY: o.originY === 'center' ? o.top : o.top + h / 2,
                bottom: o.originY === 'center' ? o.top + h / 2 : o.top + h,
                w, h
            };
        };

        const a = getMetrics(anchor);

        objects.forEach(o => {
            if (o === anchor) return;
            const m = getMetrics(o);

            switch (type) {
                case 'left':
                    o.set('left', o.originX === 'center' ? a.left + m.w / 2 : a.left);
                    break;
                case 'center':
                    o.set('left', o.originX === 'center' ? a.centerX : a.centerX - m.w / 2);
                    break;
                case 'right':
                    o.set('left', o.originX === 'center' ? a.right - m.w / 2 : a.right - m.w);
                    break;
                case 'top':
                    o.set('top', o.originY === 'center' ? a.top + m.h / 2 : a.top);
                    break;
                case 'middle':
                    o.set('top', o.originY === 'center' ? a.centerY : a.centerY - m.h / 2);
                    break;
                case 'bottom':
                    o.set('top', o.originY === 'center' ? a.bottom - m.h / 2 : a.bottom - m.h);
                    break;
            }
        });

        activeObject.addWithUpdate();
        manager.canvas.requestRenderAll();
        manager.saveHistory();
    },

    distribute(manager, type) {
        const activeObject = manager.canvas.getActiveObject();
        if (!activeObject || activeObject.type !== 'activeSelection') return;

        const objects = activeObject.getObjects();
        if (objects.length < 3) return;

        const getMetrics = (o) => {
            const w = o.width * o.scaleX;
            const h = o.height * o.scaleY;
            return {
                centerX: o.originX === 'center' ? o.left : o.left + w / 2,
                centerY: o.originY === 'center' ? o.top : o.top + h / 2,
                w, h
            };
        };

        if (type === 'h') {
            objects.sort((a, b) => getMetrics(a).centerX - getMetrics(b).centerX);
            const first = getMetrics(objects[0]);
            const last = getMetrics(objects[objects.length - 1]);
            const totalSpan = last.centerX - first.centerX;
            const step = totalSpan / (objects.length - 1);
            
            for (let i = 1; i < objects.length - 1; i++) {
                const targetCenter = first.centerX + i * step;
                const m = getMetrics(objects[i]);
                objects[i].set('left', objects[i].originX === 'center' ? targetCenter : targetCenter - m.w / 2);
            }
        } else {
            objects.sort((a, b) => getMetrics(a).centerY - getMetrics(b).centerY);
            const first = getMetrics(objects[0]);
            const last = getMetrics(objects[objects.length - 1]);
            const totalSpan = last.centerY - first.centerY;
            const step = totalSpan / (objects.length - 1);
            
            for (let i = 1; i < objects.length - 1; i++) {
                const targetCenter = first.centerY + i * step;
                const m = getMetrics(objects[i]);
                objects[i].set('top', objects[i].originY === 'center' ? targetCenter : targetCenter - m.h / 2);
            }
        }

        activeObject.addWithUpdate();
        manager.canvas.requestRenderAll();
        manager.saveHistory();
    }
};
