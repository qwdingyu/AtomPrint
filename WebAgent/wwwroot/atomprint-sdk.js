/**
 * AtomPrint SDK v2.0.0
 * - StrictMode/API Key friendly
 * - Unified error handling + timeout
 * - Covers print/layout/monitoring/discovery/auth APIs
 */
class AtomPrint {
    /**
     * @param {string} baseUrl WebAgent base URL, e.g. http://127.0.0.1:5099
     * @param {object|string} options string keeps backward compatibility (token)
     */
    constructor(baseUrl = '', options = {}) {
        this.baseUrl = (baseUrl || (typeof window !== 'undefined' ? window.location.origin : '')).replace(/\/$/, '');
        this.timeoutMs = 15000;
        this.apiKey = '';
        this.bearerToken = '';
        this.rawAuthorization = '';
        this.dispatchMode = '';

        if (typeof options === 'string') {
            this.setToken(options);
        } else if (options && typeof options === 'object') {
            if (options.timeoutMs) this.timeoutMs = options.timeoutMs;
            if (options.apiKey) this.apiKey = options.apiKey;
            if (options.bearerToken) this.setBearerToken(options.bearerToken);
            if (options.token) this.setToken(options.token);
            if (options.dispatchMode) this.setDispatchMode(options.dispatchMode);
        }
    }

    setBaseUrl(baseUrl) {
        this.baseUrl = (baseUrl || '').replace(/\/$/, '');
    }

    setApiKey(apiKey) {
        this.apiKey = (apiKey || '').trim();
    }

    setBearerToken(token) {
        const value = (token || '').trim();
        this.bearerToken = value.replace(/^Bearer\s+/i, '');
    }

    /**
     * Backward compatibility:
     * - if starts with "Bearer ", use bearer token
     * - otherwise put into Authorization as raw value
     */
    setToken(token) {
        const value = (token || '').trim();
        if (!value) {
            this.bearerToken = '';
            this.rawAuthorization = '';
            return;
        }

        if (/^Bearer\s+/i.test(value)) {
            this.setBearerToken(value);
            this.rawAuthorization = '';
            return;
        }

        this.rawAuthorization = value;
    }

    setTimeout(timeoutMs) {
        const parsed = Number(timeoutMs);
        if (Number.isFinite(parsed) && parsed > 0) {
            this.timeoutMs = parsed;
        }
    }

    setDispatchMode(mode) {
        const value = (mode || '').trim().toLowerCase();
        if (value === 'queued' || value === 'inline') {
            this.dispatchMode = value;
            return;
        }

        this.dispatchMode = '';
    }

    async printRaw(address, content, type = 'tcp', protocol = 'ZPL', options = {}) {
        return this._request('POST', '/api/print/text', {
            body: {
                taskId: options.taskId || this._generateUUID(),
                priority: this._normalizePriority(options.priority),
                partitionKey: this._normalizePartitionKey(options.partitionKey),
                address,
                content,
                type,
                protocol,
                dispatchMode: this._resolveDispatchMode(options)
            }
        });
    }

    async printTemplate(address, templateContent, variables = {}, type = 'tcp', protocol = 'ZPL', options = {}) {
        return this._request('POST', '/api/print/template', {
            body: {
                taskId: options.taskId || this._generateUUID(),
                priority: this._normalizePriority(options.priority),
                partitionKey: this._normalizePartitionKey(options.partitionKey),
                address,
                templateContent,
                variables,
                type,
                protocol,
                dispatchMode: this._resolveDispatchMode(options)
            }
        });
    }

    async printImage(address, base64Image, x = 0, y = 0, type = 'tcp', protocol = 'ZPL', options = {}) {
        return this._request('POST', '/api/print/image', {
            body: {
                taskId: options.taskId || this._generateUUID(),
                priority: this._normalizePriority(options.priority),
                partitionKey: this._normalizePartitionKey(options.partitionKey),
                address,
                base64Image,
                x,
                y,
                type,
                protocol,
                dispatchMode: this._resolveDispatchMode(options)
            }
        });
    }

    async printPdf(address, base64Pdf, dpi = 203, type = 'tcp', protocol = 'ZPL', options = {}) {
        return this._request('POST', '/api/print/pdf', {
            body: {
                taskId: options.taskId || this._generateUUID(),
                priority: this._normalizePriority(options.priority),
                partitionKey: this._normalizePartitionKey(options.partitionKey),
                address,
                base64Pdf,
                dpi,
                type,
                protocol,
                dispatchMode: this._resolveDispatchMode(options)
            }
        });
    }

    async getStatus(address, type = 'tcp', protocol = 'ZPL') {
        return this._request('GET', '/api/print/status', {
            query: { address, type, protocolType: protocol }
        });
    }

    async getPrintJob(taskId) {
        return this._request('GET', `/api/print/jobs/${encodeURIComponent(taskId || '')}`);
    }

    async waitPrintJob(taskId, options = {}) {
        const timeoutMs = Number(options.timeoutMs || 60000);
        const intervalMs = Number(options.intervalMs || 600);
        const start = Date.now();

        while (Date.now() - start <= timeoutMs) {
            const resp = await this.getPrintJob(taskId);
            if (!resp || resp.success === false) {
                return resp;
            }

            const payload = resp.data || {};
            const status = (payload.status || payload.Status || '').toString();
            if (status === 'Success' || status === 'DeadLetter' || status === 'Error') {
                return resp;
            }

            await new Promise(resolve => setTimeout(resolve, intervalMs));
        }

        return {
            success: false,
            statusCode: 0,
            message: `waitPrintJob timeout after ${timeoutMs}ms`,
            data: { taskId }
        };
    }

    async smartPrint(templateName, data, printerId = null) {
        return this._request('POST', '/api/template/print', {
            body: { templateName, data, printerId }
        });
    }

    async printLayout(address, layout, options = {}) {
        return this._request('POST', '/api/layout/print', {
            body: {
                taskId: options.taskId || this._generateUUID(),
                type: options.type || 'tcp',
                address,
                protocol: options.protocol || 'ZPL',
                dpi: options.dpi || 203,
                layout,
                variables: options.variables || {}
            }
        });
    }

    async previewLayout(layout) {
        return this._request('POST', '/api/layout/preview', {
            body: layout,
            responseType: 'blob'
        });
    }

    async discover() {
        return this._request('GET', '/api/discovery/printers');
    }

    async authMe() {
        return this._request('GET', '/api/auth/me');
    }

    async getPool() {
        return this._request('GET', '/api/monitoring/pool');
    }

    async getPrintersStatus() {
        return this._request('GET', '/api/monitoring/printers-status');
    }

    async _request(method, path, options = {}) {
        const query = options.query || null;
        const responseType = options.responseType || 'json';
        const timeoutMs = options.timeoutMs || this.timeoutMs;

        const url = new URL(`${this.baseUrl}${path}`);
        if (query) {
            for (const [key, value] of Object.entries(query)) {
                if (value !== undefined && value !== null) {
                    url.searchParams.set(key, String(value));
                }
            }
        }

        const controller = new AbortController();
        const timer = setTimeout(() => controller.abort(), timeoutMs);

        try {
            const headers = this._buildHeaders();
            const init = {
                method,
                headers,
                signal: controller.signal
            };

            if (options.body !== undefined) {
                init.body = JSON.stringify(options.body);
            }

            const response = await fetch(url.toString(), init);

            if (responseType === 'blob') {
                const body = await response.blob();
                if (!response.ok) {
                    return {
                        success: false,
                        statusCode: response.status,
                        message: `HTTP ${response.status}`,
                        error: await this._safeReadText(body)
                    };
                }
                return { success: true, statusCode: response.status, data: body };
            }

            const parsed = await this._safeParseJson(response);
            if (!response.ok) {
                return {
                    success: false,
                    statusCode: response.status,
                    message: parsed && parsed.message ? parsed.message : `HTTP ${response.status}`,
                    data: parsed
                };
            }

            return parsed;
        } catch (error) {
            const isAbort = error && error.name === 'AbortError';
            return {
                success: false,
                statusCode: 0,
                message: isAbort ? `Request timeout after ${timeoutMs}ms` : (error && error.message ? error.message : 'Network error')
            };
        } finally {
            clearTimeout(timer);
        }
    }

    _buildHeaders() {
        const headers = { 'Content-Type': 'application/json' };

        if (this.apiKey) {
            headers['X-Atom-ApiKey'] = this.apiKey;
        } else if (this.bearerToken) {
            headers['Authorization'] = `Bearer ${this.bearerToken}`;
        } else if (this.rawAuthorization) {
            headers['Authorization'] = this.rawAuthorization;
        }

        return headers;
    }

    async _safeParseJson(response) {
        const text = await response.text();
        if (!text) return {};

        try {
            return JSON.parse(text);
        } catch {
            return { success: response.ok, message: text };
        }
    }

    async _safeReadText(blob) {
        try {
            return await blob.text();
        } catch {
            return '';
        }
    }

    _resolveDispatchMode(options = {}) {
        const local = (options.dispatchMode || '').trim().toLowerCase();
        if (local === 'queued' || local === 'inline') {
            return local;
        }

        if (this.dispatchMode === 'queued' || this.dispatchMode === 'inline') {
            return this.dispatchMode;
        }

        return '';
    }

    _normalizePriority(priority) {
        const parsed = Number(priority);
        if (!Number.isFinite(parsed)) return 0;
        if (parsed > 100) return 100;
        if (parsed < -100) return -100;
        return Math.trunc(parsed);
    }

    _normalizePartitionKey(partitionKey) {
        const value = (partitionKey || '').trim();
        return value;
    }

    _generateUUID() {
        return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
            const r = Math.random() * 16 | 0;
            const v = c === 'x' ? r : (r & 0x3 | 0x8);
            return v.toString(16);
        });
    }
}

if (typeof window !== 'undefined') {
    window.AtomPrint = AtomPrint;
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = AtomPrint;
}
