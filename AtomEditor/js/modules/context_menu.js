/**
 * ContextMenu
 * Handles right-click context selection on Fabric objects
 */
export class ContextMenu {
    constructor(canvasManager) {
        this.canvasManager = canvasManager;
        this.menu = null;
        this.activeObject = null;
        this._initDom();
        this._bindEvents();
    }

    _initDom() {
        const div = document.createElement('div');
        div.id = 'ctx-menu';
        div.className = 'ctx-menu';
        div.style.display = 'none';
        div.innerHTML = `
            <ul>
                <li data-action="props" style="color:#007acc; font-weight:bold">⚙️ Parameters (参数)</li>
                <li class="separator"></li>
                <li data-action="front">Bring to Front</li>
                <li data-action="back">Send to Back</li>
                <li class="separator"></li>
                <li data-action="copy">Clone</li>
                <li data-action="delete" class="danger">Delete</li>
            </ul>
        `;
        document.body.appendChild(div);
        this.menu = div;
    }

    _bindEvents() {
        // 1. Right Click on Canvas
        const canvasEl = this.canvasManager.canvas.upperCanvasEl;
        canvasEl.addEventListener('contextmenu', (e) => this._onContextMenu(e));

        // 2. Click Menu Item
        this.menu.addEventListener('click', (e) => {
            const action = e.target.dataset.action;
            if (action && this.activeObject) {
                this._executeAction(action);
                this.hide();
            }
        });

        // 3. Click Elsewhere to Close
        document.addEventListener('click', (e) => {
            if (!this.menu.contains(e.target)) this.hide();
        });
    }

    _onContextMenu(e) {
        e.preventDefault();
        
        // Find target fabric selection
        // Fabric's findTarget requires pointer relative to canvas
        const pointer = this.canvasManager.canvas.getPointer(e);
        const target = this.canvasManager.canvas.findTarget(e, false);

        if (target) {
            this.canvasManager.canvas.setActiveObject(target);
            this.activeObject = target;
            this.show(e.clientX, e.clientY);
        } else {
            this.hide();
        }
    }

    show(x, y) {
        this.menu.style.left = `${x}px`;
        this.menu.style.top = `${y}px`;
        this.menu.style.display = 'block';
    }

    hide() {
        this.menu.style.display = 'none';
        this.activeObject = null;
    }

    _executeAction(action) {
        const obj = this.activeObject;
        const canvas = this.canvasManager.canvas;

        switch(action) {
            case 'front':
                if (obj.type === 'activeSelection') {
                    obj.forEachObject(o => canvas.bringToFront(o));
                } else {
                    canvas.bringToFront(obj);
                }
                break;
            case 'back':
                if (obj.type === 'activeSelection') {
                    // Reverse to keep relative order
                    const objs = obj.getObjects().slice().reverse();
                    objs.forEach(o => canvas.sendToBack(o));
                } else {
                    canvas.sendToBack(obj);
                }
                break;
            case 'props':
                window.dispatchEvent(new CustomEvent('atom:show-props', { detail: { target: obj } }));
                break;
            case 'delete':
                if (obj.type === 'activeSelection') {
                    obj.forEachObject(o => canvas.remove(o));
                    canvas.discardActiveObject();
                } else {
                    canvas.remove(obj);
                }
                break;
            case 'copy':
                obj.clone((cloned) => {
                    canvas.discardActiveObject();
                    cloned.set({
                        left: cloned.left + 10,
                        top: cloned.top + 10,
                        evented: true
                    });
                    if (cloned.type === 'activeSelection') {
                        // active selection needs special handling
                        cloned.canvas = canvas;
                        cloned.forEachObject((o) => canvas.add(o));
                        cloned.setCoords();
                    } else {
                        canvas.add(cloned);
                    }
                    canvas.setActiveObject(cloned);
                    canvas.requestRenderAll();
                });
                return; // clone is async/special
        }
        canvas.requestRenderAll();
    }
}
