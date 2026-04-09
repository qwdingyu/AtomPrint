(function () {
  "use strict";

  const state = {
    strictMode: true,
    lastType: "tcp",
    lastSentTaskId: "",
    lastResponseTimestampMs: null,
  };
  const AUTO_QUERY_DELAY_MS = 250;

  const refs = {
    baseUrl: document.getElementById("baseUrl"),
    apiKey: document.getElementById("apiKey"),
    refreshKey: document.getElementById("refreshKey"),
    printType: document.getElementById("printType"),
    address: document.getElementById("address"),
    taskId: document.getElementById("taskId"),
    regenTaskId: document.getElementById("regenTaskId"),
    content: document.getElementById("content"),
    autoQueryAfterSend: document.getElementById("autoQueryAfterSend"),
    selfCheck: document.getElementById("selfCheck"),
    sendText: document.getElementById("sendText"),
    queryStatus: document.getElementById("queryStatus"),
    clearResponse: document.getElementById("clearResponse"),
    copyResponse: document.getElementById("copyResponse"),
    responseMeta: document.getElementById("responseMeta"),
    response: document.getElementById("response"),
    statusBar: document.getElementById("statusBar"),
  };

  init();

  function init() {
    refs.baseUrl.value = window.location.origin;
    refs.taskId.value = newTaskId();
    refs.printType.value = "tcp";
    refs.address.value = presetByType("tcp");
    refs.address.placeholder = `示例: ${presetByType("tcp")}`;
    updateQueryStatusEnabled(false);

    refs.refreshKey.addEventListener("click", loadKeyStatus);
    refs.baseUrl.addEventListener("change", onConnectionChanged);
    refs.apiKey.addEventListener("input", onConnectionChanged);
    refs.regenTaskId.addEventListener("click", () => {
      refs.taskId.value = newTaskId();
      syncQueryStatusByTaskId();
      setStatus("taskId 已重置。", true);
    });
    refs.taskId.addEventListener("input", syncQueryStatusByTaskId);
    refs.printType.addEventListener("change", onTypeChange);
    refs.selfCheck.addEventListener("click", onSelfCheck);
    refs.sendText.addEventListener("click", onSendText);
    refs.queryStatus.addEventListener("click", onQueryStatus);
    refs.clearResponse.addEventListener("click", onClearResponse);
    refs.copyResponse.addEventListener("click", onCopyResponse);

    loadRuntimeInfo();
    loadKeyStatus();
  }

  async function loadRuntimeInfo() {
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const resp = await fetch(`${baseUrl}/api/runtime/info`, {
        method: "GET",
      });
      const payload = await safeJson(resp);
      if (resp.ok && payload && payload.success && payload.data) {
        state.strictMode = !!payload.data.strictMode;
      }
    } catch {
      // ignore
    }
  }

  async function loadKeyStatus() {
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const resp = await fetch(`${baseUrl}/api/runtime/key-status`, {
        method: "GET",
      });
      const payload = await safeJson(resp);
      renderResponse(payload);
      if (!resp.ok || !payload || !payload.success || !payload.data) {
        setStatus("读取 Key 状态失败。", false);
        return;
      }

      const data = payload.data;
      state.strictMode = !!data.strictMode;
      if (data.canAutoFill && data.apiKey && !refs.apiKey.value.trim()) {
        refs.apiKey.value = data.apiKey;
      }
      setStatus("已刷新运行 Key 状态。", true);
    } catch (error) {
      renderResponse({
        success: false,
        message: "读取 Key 状态异常",
        data: { error: String(error) },
      });
      setStatus("读取 Key 状态异常。", false);
    }
  }

  function onTypeChange() {
    const previous = presetByType(state.lastType);
    const next = presetByType(refs.printType.value);
    const current = (refs.address.value || "").trim();

    if (!current || current === previous) {
      refs.address.value = next;
    }

    refs.address.placeholder = `示例: ${next}`;
    state.lastType = refs.printType.value;
  }

  async function onSelfCheck() {
    try {
      setStatus("正在执行一键自检...", true);
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const resp = await fetch(`${baseUrl}/api/runtime/self-check`, {
        method: "GET",
        headers: buildHeaders(refs.apiKey.value.trim()),
      });
      const payload = await safeJson(resp);
      renderResponse(payload);

      if (!resp.ok || !payload || !payload.success || !payload.data) {
        setStatus(`一键自检失败（HTTP ${resp.status}）。`, false);
        return;
      }

      const data = payload.data;
      if (data.recommended) {
        refs.printType.value = data.recommended.type || refs.printType.value;
        refs.address.value = data.recommended.address || refs.address.value;
        refs.address.placeholder = `示例: ${presetByType(refs.printType.value)}`;
        state.lastType = refs.printType.value;
      }

      if (data.overallReady) {
        setStatus("一键自检通过，可直接发送文本打印。", true);
      } else {
        setStatus("一键自检完成，请按返回建议修正配置。", false);
      }
    } catch (error) {
      renderResponse({
        success: false,
        message: "一键自检异常",
        data: { error: String(error) },
      });
      setStatus("一键自检异常。", false);
    }
  }

  async function onSendText() {
    try {
      const request = buildRequest();
      if (!request.ok) {
        setStatus(request.message, false);
        return;
      }

      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const resp = await fetch(`${baseUrl}/api/print/text`, {
        method: "POST",
        headers: buildHeaders(refs.apiKey.value.trim()),
        body: JSON.stringify(request.body),
      });
      const payload = await safeJson(resp);
      renderResponse(payload);

      if (resp.ok && payload && payload.success) {
        state.lastSentTaskId = request.body.taskId;
        updateQueryStatusEnabled(true);
        if (refs.autoQueryAfterSend.checked) {
          setStatus("文本打印请求已发送，正在自动回查状态...", true);
          await delay(AUTO_QUERY_DELAY_MS);
          await queryStatusCore(request.body.taskId, true);
        } else {
          setStatus("文本打印请求已发送。", true);
        }
        return;
      }

      updateQueryStatusEnabled(false);
      setStatus(`发送失败（HTTP ${resp.status}）。`, false);
    } catch (error) {
      updateQueryStatusEnabled(false);
      renderResponse({
        success: false,
        message: "发送异常",
        data: { error: String(error) },
      });
      setStatus("发送异常。", false);
    }
  }

  async function onQueryStatus() {
    if (refs.queryStatus.disabled) {
      setStatus("请先发送文本打印，再查询状态。", false);
      return;
    }

    await queryStatusCore((refs.taskId.value || "").trim(), false);
  }

  async function queryStatusCore(taskId, fromAuto) {
    try {
      if (!taskId) {
        setStatus("请先填写 taskId。", false);
        return;
      }

      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const resp = await fetch(
        `${baseUrl}/api/print/status/${encodeURIComponent(taskId)}`,
        {
          method: "GET",
          headers: buildHeaders(refs.apiKey.value.trim()),
        },
      );
      const payload = await safeJson(resp);
      renderResponse(payload);

      if (resp.ok) {
        setStatus(fromAuto ? "自动回查成功。" : "状态回查成功。", true);
      } else {
        setStatus(
          fromAuto
            ? `自动回查失败（HTTP ${resp.status}）。`
            : `状态回查失败（HTTP ${resp.status}）。`,
          false,
        );
      }
    } catch (error) {
      renderResponse({
        success: false,
        message: "状态回查异常",
        data: { error: String(error) },
      });
      setStatus(fromAuto ? "自动回查异常。" : "状态回查异常。", false);
    }
  }

  function onClearResponse() {
    refs.response.textContent = "等待请求...";
    if (refs.responseMeta) {
      refs.responseMeta.textContent = "等待服务端响应时间戳...";
      refs.responseMeta.classList.remove("warn");
    }
    state.lastResponseTimestampMs = null;
    setStatus("已清空响应结果。", true);
  }

  function syncQueryStatusByTaskId() {
    const currentTaskId = (refs.taskId.value || "").trim();
    const canQuery =
      !!currentTaskId &&
      !!state.lastSentTaskId &&
      currentTaskId === state.lastSentTaskId;
    updateQueryStatusEnabled(canQuery);
  }

  function updateQueryStatusEnabled(enabled) {
    refs.queryStatus.disabled = !enabled;
    refs.queryStatus.title = enabled
      ? "查询最近一次成功发送任务的状态"
      : "请先发送打印文本";
  }

  function onConnectionChanged() {
    state.lastSentTaskId = "";
    updateQueryStatusEnabled(false);
  }

  async function onCopyResponse() {
    const text = refs.response.textContent || "";
    if (!text.trim()) {
      setStatus("当前没有可复制内容。", false);
      return;
    }

    try {
      if (
        navigator.clipboard &&
        typeof navigator.clipboard.writeText === "function"
      ) {
        await navigator.clipboard.writeText(text);
        setStatus("响应结果已复制。", true);
        return;
      }
    } catch {
      // ignore
    }

    setStatus("复制失败，请手工复制。", false);
  }

  function buildRequest() {
    const address = (refs.address.value || "").trim();
    const content = refs.content.value || "";
    const taskId = (refs.taskId.value || "").trim() || newTaskId();
    const apiKey = (refs.apiKey.value || "").trim();

    if (!normalizeBaseUrl(refs.baseUrl.value)) {
      return { ok: false, message: "请填写 API Base URL。" };
    }
    if (state.strictMode && !apiKey) {
      return { ok: false, message: "StrictMode 开启时请填写 API Key。" };
    }
    if (!address) {
      return { ok: false, message: "请填写打印机地址。" };
    }
    if (!content.trim()) {
      return { ok: false, message: "打印内容不能为空。" };
    }

    refs.taskId.value = taskId;
    return {
      ok: true,
      body: {
        taskId,
        address,
        type: refs.printType.value,
        protocol: "ZPL",
        content,
      },
    };
  }

  function setStatus(text, ok) {
    refs.statusBar.textContent = `${text} (${new Date().toLocaleTimeString()})`;
    refs.statusBar.classList.toggle("error", !ok);
  }

  function renderResponse(payload) {
    refs.response.textContent = JSON.stringify(payload, null, 2);
    updateResponseMeta(payload);
  }

  function updateResponseMeta(payload) {
    if (!refs.responseMeta) {
      return;
    }

    const timestamp = extractResponseTimestampUtc(payload);
    if (!timestamp) {
      refs.responseMeta.textContent =
        "服务端时间戳: 未提供（可能是本地拼装结果）。";
      refs.responseMeta.classList.add("warn");
      return;
    }

    const currentMs = Date.parse(timestamp);
    if (!Number.isFinite(currentMs)) {
      refs.responseMeta.textContent = "服务端时间戳格式异常。";
      refs.responseMeta.classList.add("warn");
      return;
    }

    const deltaText =
      state.lastResponseTimestampMs == null
        ? "首个响应"
        : `+${Math.max(0, currentMs - state.lastResponseTimestampMs)} ms`;
    refs.responseMeta.textContent = `服务端时间戳: ${formatLocalTimeWithMs(currentMs)} | 与上次间隔: ${deltaText}`;
    refs.responseMeta.classList.remove("warn");
    state.lastResponseTimestampMs = currentMs;
  }

  function extractResponseTimestampUtc(payload) {
    if (!payload || typeof payload !== "object") {
      return "";
    }

    if (
      typeof payload.timestampUtc === "string" &&
      payload.timestampUtc.trim()
    ) {
      return payload.timestampUtc.trim();
    }

    const stack = [payload];
    let depth = 0;
    while (stack.length && depth < 3) {
      const size = stack.length;
      for (let i = 0; i < size; i += 1) {
        const current = stack.shift();
        if (!current || typeof current !== "object") {
          continue;
        }

        for (const key of Object.keys(current)) {
          const value = current[key];
          if (
            key === "timestampUtc" &&
            typeof value === "string" &&
            value.trim()
          ) {
            return value.trim();
          }
          if (value && typeof value === "object") {
            stack.push(value);
          }
        }
      }
      depth += 1;
    }

    return "";
  }

  function formatLocalTimeWithMs(ms) {
    const date = new Date(ms);
    const pad = (value, size = 2) => String(value).padStart(size, "0");
    return (
      `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ` +
      `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.` +
      `${pad(date.getMilliseconds(), 3)}`
    );
  }

  function buildHeaders(apiKey) {
    const headers = { "Content-Type": "application/json" };
    if (apiKey) {
      headers["X-Atom-ApiKey"] = apiKey;
    }
    return headers;
  }

  function normalizeBaseUrl(value) {
    const raw = String(value || "").trim();
    return raw.replace(/\/+$/, "");
  }

  function presetByType(type) {
    const normalized = String(type || "").toLowerCase();
    if (normalized === "file") {
      return "/tmp/simple_text.zpl";
    }
    if (normalized === "usb") {
      return "/dev/usb/lp0";
    }
    if (normalized === "serial" || normalized === "com") {
      return "COM3:9600";
    }
    return "127.0.0.1:9100";
  }

  function newTaskId() {
    if (window.crypto && typeof window.crypto.randomUUID === "function") {
      return window.crypto.randomUUID();
    }
    return "task-" + Math.random().toString(16).slice(2) + "-" + Date.now();
  }

  async function safeJson(response) {
    const text = await response.text();
    if (!text) {
      return {};
    }
    try {
      return JSON.parse(text);
    } catch {
      return { success: response.ok, message: text };
    }
  }

  function delay(ms) {
    return new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
  }
})();
