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

    async getStatus(taskIdOrAddress, type = 'tcp', protocol = 'ZPL') {
        const value = (taskIdOrAddress || '').toString().trim();
        if (!value) {
            return {
                success: false,
                statusCode: 400,
                message: 'taskId/address is required',
                errorCode: 'INPUT_REQUIRED'
            };
        }

        // Backward-compatible behavior:
        // - If input looks like a host/path, query printer status.
        // - Otherwise, query print job status by taskId.
        const looksLikeAddress = /[:/\\]/.test(value);
        if (looksLikeAddress) {
            return this._request('GET', '/api/print/status', {
                query: { address: value, type, protocolType: protocol }
            });
        }

        return this._request('GET', `/api/print/status/${encodeURIComponent(value)}`);
    }

    async queryPrinterStatus(address, type = 'tcp', protocol = 'ZPL') {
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
            if (status === 'Success' || status === 'DeadLetter' || status === 'Error' || status === 'Expired') {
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
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('smartPrint');
        }
        return this._request('POST', '/api/template/print', {
            body: { templateName, data, printerId }
        });
    }

    async printLayout(address, layout, options = {}) {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('printLayout');
        }
        const validation = await this.validateLayout(layout, options);
        if (!validation || validation.success === false) {
            return validation;
        }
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

    async validateLayout(layout, options = {}) {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('validateLayout');
        }
        const payload = Object.assign({}, layout || {});
        if (options && options.dpi && !payload.dpi) {
            payload.dpi = options.dpi;
        }
        return this._request('POST', '/api/layout/validate', {
            body: payload
        });
    }

    async previewLayout(layout, options = {}) {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('previewLayout');
        }
        const validation = await this.validateLayout(layout, options);
        if (!validation || validation.success === false) {
            return validation;
        }
        return this._request('POST', '/api/layout/preview', {
            body: layout,
            responseType: 'blob'
        });
    }

    async discover() {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('discover');
        }
        return this._request('GET', '/api/discovery/printers');
    }

    async authMe() {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('authMe');
        }
        return this._request('GET', '/api/auth/me');
    }

    async getPool() {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('getPool');
        }
        return this._request('GET', '/api/monitoring/pool');
    }

    async getPrintersStatus() {
        if (await this._isSimpleAgentRuntime()) {
            return this._unsupportedForSimple('getPrintersStatus');
        }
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
                    const parsedError = await this._safeParseBlobJson(body);
                    return {
                        success: false,
                        statusCode: response.status,
                        message: parsedError && parsedError.message ? parsedError.message : `HTTP ${response.status}`,
                        errorCode: parsedError && parsedError.errorCode ? parsedError.errorCode : '',
                        data: parsedError && parsedError.data ? parsedError.data : parsedError,
                        error: parsedError ? '' : await this._safeReadText(body)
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
                    errorCode: parsed && parsed.errorCode ? parsed.errorCode : '',
                    data: parsed && parsed.data !== undefined ? parsed.data : parsed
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

    async _safeParseBlobJson(blob) {
        try {
            const text = await blob.text();
            if (!text) return null;
            return JSON.parse(text);
        } catch {
            return null;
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

    async _getCapabilitiesCached() {
        if (this._capabilitiesCache !== undefined) {
            return this._capabilitiesCache;
        }

        try {
            const caps = await this._request('GET', '/api/capabilities', { timeoutMs: 3000 });
            this._capabilitiesCache = caps;
            return caps;
        } catch {
            this._capabilitiesCache = null;
            return null;
        }
    }

    async _isSimpleAgentRuntime() {
        const caps = await this._getCapabilitiesCached();
        const data = caps && caps.data ? caps.data : null;
        if (!data) {
            return false;
        }

        const edition = (data.edition || '').toString().toLowerCase();
        const agent = (data.agent || '').toString().toLowerCase();
        return edition === 'standard' || agent === 'simpleagent';
    }

    _unsupportedForSimple(methodName) {
        return {
            success: false,
            statusCode: 400,
            errorCode: 'UNSUPPORTED_IN_SIMPLEAGENT',
            message: `${methodName} is not supported in SimpleAgent (Standard Edition).`
        };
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
