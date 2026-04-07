export class SetupWizard {
    constructor(options) {
        this.options = options; // { onComplete: (config) => {}, autoShow: true }
        this.render();
        if (options.autoShow === false) {
            document.getElementById('setup-modal').style.display = 'none';
        }
    }

    render() {
        const modalHtml = `
            <div id="setup-modal" class="modal-overlay">
                <div class="modal-card">
                    <div class="modal-header">
                        <h2>🚀 New Label Setup</h2>
                    </div>
                    <div class="modal-body">
                        <div class="form-group">
                            <label>Width (mm)</label>
                            <input type="number" id="setup-width" value="100" min="10" max="300">
                        </div>
                        <div class="form-group">
                            <label>Height (mm)</label>
                            <input type="number" id="setup-height" value="150" min="10" max="500">
                        </div>
                        <div class="form-group">
                            <label>Target Printer DPI</label>
                            <select id="setup-dpi">
                                <option value="8">203 DPI (Standard)</option>
                                <option value="12">300 DPI (High Res)</option>
                                <option value="24">600 DPI (Ultra)</option>
                            </select>
                        </div>
                        <div class="prop-group">
                            <label>Common Sizes (常用预设)</label>
                            <div style="display:flex; gap:5px; flex-wrap:wrap">
                                <button class="data-btn" onclick="document.getElementById('setup-width').value=40;document.getElementById('setup-height').value=30">40x30</button>
                                <button class="data-btn" onclick="document.getElementById('setup-width').value=60;document.getElementById('setup-height').value=40">60x40</button>
                                <button class="data-btn" onclick="document.getElementById('setup-width').value=100;document.getElementById('setup-height').value=150">100x150</button>
                                <button class="data-btn" onclick="document.getElementById('setup-width').value=100;document.getElementById('setup-height').value=100">100x100</button>
                            </div>
                        </div>
                        <div class="info-box">
                            💡 Tip: Make sure this matches your physical label size.
                        </div>
                    </div>
                    <div class="modal-footer">
                        <button id="btn-cancel-setup" class="secondary-btn" style="background:#444;border:none;color:white;padding:10px 20px;border-radius:4px;cursor:pointer;margin-right:10px">Cancel</button>
                        <button id="btn-start-design" class="primary-btn">Start Designing</button>
                    </div>
                </div>
            </div>
        `;

        // Inject into DOM if not exists
        if (!document.getElementById('setup-modal')) {
            document.body.insertAdjacentHTML('beforeend', modalHtml);
        }

        // Bind Events
        document.getElementById('btn-start-design').onclick = () => this.handleComplete();
        const cancelBtn = document.getElementById('btn-cancel-setup');
        if (cancelBtn) {
            cancelBtn.onclick = () => {
                document.getElementById('setup-modal').style.display = 'none';
            };
        }
    }

    handleComplete() {
        const w = parseFloat(document.getElementById('setup-width').value);
        const h = parseFloat(document.getElementById('setup-height').value);
        const dpiVal = parseInt(document.getElementById('setup-dpi').value);

        if (w > 0 && h > 0) {
            document.getElementById('setup-modal').style.display = 'none';
            if (this.options.onComplete) {
                // INTERNAL SYSTEM ALWAYS USES DPM (dots per mm)
                // 203 DPI -> 8.0 DPM, 600 DPI -> 23.6 DPM
                const dpm = dpiVal / 25.4;
                this.options.onComplete({ width: w, height: h, dpi: dpm });
            }
        }
    }

    show() {
        document.getElementById('setup-modal').style.display = 'flex';
    }
}
