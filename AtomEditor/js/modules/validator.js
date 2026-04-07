/**
 * AtomPrint Canvas - Validator Engine
 * Checks for layout risks, text overflows, and size issues.
 */

export const Validator = {
    checkBoundaries(manager) {
        if (!manager.canvas) return 0;
        
        const objects = manager.canvas.getObjects();
        let issuesFound = 0;

        objects.forEach(obj => {
            let hasIssue = false;
            
            // 1. Text Overflow Check
            if (obj.type === 'textbox') {
                const actualHeight = obj.height * obj.scaleY;
                // calcTextHeight() gives unscaled height, so we scale it to compare with actualHeight
                // WAIT: calcTextHeight() is strictly internal font metrics. 
                // We need to compare displayed height.
                const contentHeight = obj.calcTextHeight(); 
                
                // If content height > box height (accounting for scale? No, inside textbox scale applies to both?)
                // Fabric Textbox: height is the box height.
                // We can check if textLines exceed height.
                if (contentHeight > obj.height + 2) {
                    hasIssue = true;
                }
            } else if (obj.type === 'text') {
                if (obj.getScaledWidth() > manager.canvas.width * 0.95) hasIssue = true;
            }

            // 2. Barcode Readability Check
            if (['barcode', 'qrcode', 'datamatrix'].includes(obj.atomType)) {
                 if (obj.getScaledWidth() < 25) hasIssue = true; 
            }

            // Visual Feedback
            if (hasIssue) {
                if (!obj.stateAtValidation) {
                    obj.stateAtValidation = { stroke: obj.stroke, strokeWidth: obj.strokeWidth, strokeDashArray: obj.strokeDashArray };
                }
                obj.set({
                    stroke: '#ff3333',
                    strokeWidth: 2,
                    strokeDashArray: [4, 4]
                });
                issuesFound++;
            } else {
                if (obj.stateAtValidation) {
                    obj.set(obj.stateAtValidation);
                    delete obj.stateAtValidation;
                } else if (obj.stroke === '#ff3333') {
                    // Cleanup if state was lost
                    obj.set({ stroke: null, strokeWidth: 0, strokeDashArray: null });
                }
            }
        });

        manager.canvas.requestRenderAll();
        return issuesFound;
    }
};
