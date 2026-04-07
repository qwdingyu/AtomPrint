const http = require('http');
const https = require('https');
const { URL } = require('url');

/**
 * WebAgent Stress Test Script
 * 模拟高并发打印请求，验证架构稳定性和吞吐量
 */

const CONFIG = {
    url: process.env.ATOMPRINT_URL || 'http://localhost:5000/api/print/text',
    printerAddress: process.env.ATOMPRINT_PRINTER_ADDRESS || '127.0.0.1:9100',
    totalRequests: parseInt(process.env.ATOMPRINT_TOTAL_REQUESTS || '100', 10),   // 总请求数
    concurrency: parseInt(process.env.ATOMPRINT_CONCURRENCY || '10', 10),          // 并发数
    protocol: process.env.ATOMPRINT_PROTOCOL || 'ZPL',
    type: process.env.ATOMPRINT_TYPE || 'tcp',
    dispatchMode: process.env.ATOMPRINT_DISPATCH_MODE || 'queued',
    priority: parseInt(process.env.ATOMPRINT_PRIORITY || '0', 10),
    partitionKey: process.env.ATOMPRINT_PARTITION_KEY || '',
    apiKey: process.env.ATOMPRINT_API_KEY || '',
    bearerToken: process.env.ATOMPRINT_BEARER_TOKEN || '',
    timeoutMs: parseInt(process.env.ATOMPRINT_TIMEOUT_MS || '15000', 10),
    waitJob: (process.env.ATOMPRINT_WAIT_JOB || 'false').toLowerCase() === 'true',
    jobTimeoutMs: parseInt(process.env.ATOMPRINT_JOB_TIMEOUT_MS || '60000', 10),
    jobPollIntervalMs: parseInt(process.env.ATOMPRINT_JOB_POLL_INTERVAL_MS || '600', 10)
};

function printUsage() {
    console.log('Usage: node Tools/StressTest/stress_test.js [options]');
    console.log('');
    console.log('Options:');
    console.log('  --url=<http://host:port/api/print/text>');
    console.log('  --address=<printer address, default 127.0.0.1:9100>');
    console.log('  --total=<request count>');
    console.log('  --concurrency=<parallel requests>');
    console.log('  --protocol=<ZPL|TSPL|CPCL|ESCPOS>');
    console.log('  --type=<tcp|serial|usb|file>');
    console.log('  --dispatchMode=<queued|inline>');
    console.log('  --priority=<-100..100>');
    console.log('  --partitionKey=<logical partition>');
    console.log('  --apiKey=<X-Atom-ApiKey>');
    console.log('  --token=<Bearer token>');
    console.log('  --waitJob=<true|false>');
    console.log('  --jobTimeout=<ms>');
    console.log('  --jobPollInterval=<ms>');
    console.log('  --timeout=<request timeout ms>');
    console.log('  --help');
    console.log('');
    console.log('Env alternatives:');
    console.log('  ATOMPRINT_URL, ATOMPRINT_PRINTER_ADDRESS, ATOMPRINT_TOTAL_REQUESTS,');
    console.log('  ATOMPRINT_CONCURRENCY, ATOMPRINT_PROTOCOL, ATOMPRINT_TYPE,');
    console.log('  ATOMPRINT_DISPATCH_MODE, ATOMPRINT_API_KEY, ATOMPRINT_BEARER_TOKEN,');
    console.log('  ATOMPRINT_PRIORITY, ATOMPRINT_PARTITION_KEY,');
    console.log('  ATOMPRINT_TIMEOUT_MS, ATOMPRINT_WAIT_JOB, ATOMPRINT_JOB_TIMEOUT_MS, ATOMPRINT_JOB_POLL_INTERVAL_MS');
}

for (const arg of process.argv.slice(2)) {
    if (arg === '--help' || arg === '-h') {
        printUsage();
        process.exit(0);
    }

    if (!arg.startsWith('--')) continue;
    const eq = arg.indexOf('=');
    const key = eq > 0 ? arg.slice(2, eq) : arg.slice(2);
    const value = eq > 0 ? arg.slice(eq + 1) : '';
    switch (key) {
        case 'url': CONFIG.url = value; break;
        case 'address': CONFIG.printerAddress = value; break;
        case 'total': CONFIG.totalRequests = parseInt(value, 10) || CONFIG.totalRequests; break;
        case 'concurrency': CONFIG.concurrency = parseInt(value, 10) || CONFIG.concurrency; break;
        case 'protocol': CONFIG.protocol = value || CONFIG.protocol; break;
        case 'type': CONFIG.type = value || CONFIG.type; break;
        case 'dispatchMode': CONFIG.dispatchMode = value || CONFIG.dispatchMode; break;
        case 'priority': CONFIG.priority = parseInt(value, 10) || 0; break;
        case 'partitionKey': CONFIG.partitionKey = value || ''; break;
        case 'apiKey': CONFIG.apiKey = value; break;
        case 'token': CONFIG.bearerToken = value; break;
        case 'waitJob': CONFIG.waitJob = (value || '').toLowerCase() === 'true'; break;
        case 'jobTimeout': CONFIG.jobTimeoutMs = parseInt(value, 10) || CONFIG.jobTimeoutMs; break;
        case 'jobPollInterval': CONFIG.jobPollIntervalMs = parseInt(value, 10) || CONFIG.jobPollIntervalMs; break;
        case 'timeout': CONFIG.timeoutMs = parseInt(value, 10) || CONFIG.timeoutMs; break;
        default: break;
    }
}

if (CONFIG.totalRequests <= 0) CONFIG.totalRequests = 1;
if (CONFIG.concurrency <= 0) CONFIG.concurrency = 1;
if (CONFIG.concurrency > CONFIG.totalRequests) CONFIG.concurrency = CONFIG.totalRequests;

let completed = 0;
let successful = 0;
let failed = 0;
const latencies = [];
const statusCodes = new Map();

function sendRequest(id) {
    const taskId = `task_${Date.now()}_${id}`;
    const data = JSON.stringify({
        TaskId: taskId,
        Type: CONFIG.type,
        Address: CONFIG.printerAddress,
        Protocol: CONFIG.protocol,
        DispatchMode: CONFIG.dispatchMode,
        Priority: Math.max(-100, Math.min(100, CONFIG.priority || 0)),
        PartitionKey: CONFIG.partitionKey,
        Content: `^XA^FO50,50^A0N,30,30^FDStress Test Task ${id}^FS^XZ`
    });

    const endpoint = new URL(CONFIG.url);
    const client = endpoint.protocol === 'https:' ? https : http;
    const headers = {
        'Content-Type': 'application/json',
        'Content-Length': Buffer.byteLength(data)
    };
    if (CONFIG.apiKey) headers['X-Atom-ApiKey'] = CONFIG.apiKey;
    if (CONFIG.bearerToken) headers['Authorization'] = `Bearer ${CONFIG.bearerToken}`;

    const options = {
        protocol: endpoint.protocol,
        hostname: endpoint.hostname,
        port: endpoint.port || (endpoint.protocol === 'https:' ? 443 : 80),
        path: `${endpoint.pathname}${endpoint.search}`,
        method: 'POST',
        headers,
        timeout: CONFIG.timeoutMs
    };

    const startTime = Date.now();
    const req = client.request(options, (res) => {
        let body = '';
        res.on('data', (chunk) => body += chunk);
        res.on('end', async () => {
            const finalize = (ok, details) => {
                const duration = Date.now() - startTime;
                latencies.push(duration);
                completed++;
                statusCodes.set(res.statusCode, (statusCodes.get(res.statusCode) || 0) + 1);

                if (ok) {
                    successful++;
                } else {
                    failed++;
                    if (details) {
                        console.error(`[Task ${id}] Failed: ${details}`);
                    }
                }

                if (completed % Math.max(1, Math.floor(CONFIG.totalRequests / 10)) === 0) {
                    console.log(`Progress: ${completed}/${CONFIG.totalRequests} (${((completed/CONFIG.totalRequests)*100).toFixed(0)}%)`);
                }

                processNext();
            };

            if (res.statusCode !== 200) {
                finalize(false, `HTTP ${res.statusCode}: ${body}`);
                return;
            }

            if (!CONFIG.waitJob) {
                finalize(true);
                return;
            }

            const taskId = extractTaskId(body);
            if (!taskId) {
                finalize(false, 'Missing taskId in response while waitJob=true');
                return;
            }

            try {
                const job = await waitForJobCompletion(endpoint, headers, taskId);
                if (job.success) {
                    finalize(true);
                } else {
                    finalize(false, `Job ${taskId} not successful: ${job.status}`);
                }
            } catch (err) {
                finalize(false, err.message || 'Job polling failed');
            }
        });
    });

    req.on('timeout', () => {
        req.destroy(new Error(`Request timeout after ${CONFIG.timeoutMs}ms`));
    });

    req.on('error', (err) => {
        completed++;
        failed++;
        console.error(`[Task ${id}] Request Error: ${err.message}`);
        processNext();
    });

    req.write(data);
    req.end();
}

function extractTaskId(body) {
    if (!body) return '';
    try {
        const json = JSON.parse(body);
        return (json && json.data && (json.data.taskId || json.data.TaskId)) || '';
    } catch {
        return '';
    }
}

function waitForJobCompletion(endpoint, headers, taskId) {
    const start = Date.now();
    const statusPath = `/api/print/jobs/${encodeURIComponent(taskId)}`;

    return new Promise((resolve, reject) => {
        const poll = () => {
            if (Date.now() - start > CONFIG.jobTimeoutMs) {
                reject(new Error(`job timeout after ${CONFIG.jobTimeoutMs}ms`));
                return;
            }

            requestJson(endpoint, headers, 'GET', statusPath)
                .then(resp => {
                    const status = (resp && resp.data && (resp.data.status || resp.data.Status || '')).toString();
                    if (status === 'Success') {
                        resolve({ success: true, status });
                        return;
                    }

                    if (status === 'DeadLetter' || status === 'Error') {
                        resolve({ success: false, status });
                        return;
                    }

                    setTimeout(poll, CONFIG.jobPollIntervalMs);
                })
                .catch(reject);
        };

        poll();
    });
}

function requestJson(endpoint, headers, method, path) {
    const client = endpoint.protocol === 'https:' ? https : http;
    const requestHeaders = { ...headers };
    delete requestHeaders['Content-Length'];

    const options = {
        protocol: endpoint.protocol,
        hostname: endpoint.hostname,
        port: endpoint.port || (endpoint.protocol === 'https:' ? 443 : 80),
        path,
        method,
        headers: requestHeaders,
        timeout: CONFIG.timeoutMs
    };

    return new Promise((resolve, reject) => {
        const req = client.request(options, (res) => {
            let body = '';
            res.on('data', chunk => body += chunk);
            res.on('end', () => {
                if (res.statusCode !== 200) {
                    reject(new Error(`job status http ${res.statusCode}: ${body}`));
                    return;
                }

                try {
                    resolve(JSON.parse(body));
                } catch (err) {
                    reject(new Error(`invalid job status json: ${err.message}`));
                }
            });
        });

        req.on('timeout', () => req.destroy(new Error(`request timeout after ${CONFIG.timeoutMs}ms`)));
        req.on('error', reject);
        req.end();
    });
}

let nextId = 0;
function processNext() {
    if (nextId < CONFIG.totalRequests) {
        sendRequest(nextId++);
    } else if (completed === CONFIG.totalRequests) {
        report();
    }
}

function report() {
    const totalTime = Date.now() - startTimeGlobal;
    const avgLatency = latencies.length > 0
        ? latencies.reduce((a, b) => a + b, 0) / latencies.length
        : 0;
    const successRate = (successful / CONFIG.totalRequests) * 100;
    const minLatency = latencies.length > 0 ? Math.min(...latencies) : 0;
    const maxLatency = latencies.length > 0 ? Math.max(...latencies) : 0;
    const throughput = totalTime > 0 ? (CONFIG.totalRequests / (totalTime / 1000)) : 0;

    console.log('\n--- WebAgent Stress Test Report ---');
    console.log(`URL:             ${CONFIG.url}`);
    console.log(`Printer Address: ${CONFIG.printerAddress}`);
    console.log(`Total Requests:  ${CONFIG.totalRequests}`);
    console.log(`Concurrency:     ${CONFIG.concurrency}`);
    console.log(`Successful:      ${successful}`);
    console.log(`Failed:          ${failed}`);
    console.log(`Success Rate:    ${successRate.toFixed(2)}%`);
    console.log(`Avg Latency:     ${avgLatency.toFixed(2)}ms`);
    console.log(`Min Latency:     ${minLatency}ms`);
    console.log(`Max Latency:     ${maxLatency}ms`);
    console.log(`Total duration:  ${(totalTime / 1000).toFixed(2)}s`);
    console.log(`Throughput:      ${throughput.toFixed(2)} req/s`);
    if (statusCodes.size > 0) {
        console.log(`HTTP Statuses:   ${Array.from(statusCodes.entries()).map(([code, count]) => `${code}=${count}`).join(', ')}`);
    }
    console.log('------------------------------------\n');
}

console.log(`Starting stress test: ${CONFIG.totalRequests} requests, concurrency ${CONFIG.concurrency}, timeout ${CONFIG.timeoutMs}ms...`);
console.log(`Dispatch Mode: ${CONFIG.dispatchMode}, waitJob=${CONFIG.waitJob}`);
console.log(`Priority: ${CONFIG.priority}, PartitionKey: ${CONFIG.partitionKey || '(auto)'}`);
const startTimeGlobal = Date.now();

// Initial wave
for (let i = 0; i < CONFIG.concurrency; i++) {
    processNext();
}
