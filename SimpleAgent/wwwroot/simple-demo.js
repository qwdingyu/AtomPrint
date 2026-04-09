(function () {
  "use strict";

  const state = {
    mode: "text",
    uiMode: "newbie",
    strictMode: true,
    lastPrintType: "tcp",
    isSubmitting: false,
    pendingTaskIds: new Set(),
    lastResponseTimestampMs: null
  };
  const QUICK_CONFIG_STORAGE_KEY = "simpleagent_quick_config_v1";

  const refs = {
    baseUrl: document.getElementById("baseUrl"),
    apiKey: document.getElementById("apiKey"),
    copyApiKey: document.getElementById("copyApiKey"),
    experienceSwitch: document.getElementById("experienceSwitch"),
    modeNewbie: document.getElementById("modeNewbie"),
    modeExpert: document.getElementById("modeExpert"),
    experienceHint: document.getElementById("experienceHint"),
    printType: document.getElementById("printType"),
    protocol: document.getElementById("protocol"),
    address: document.getElementById("address"),
    taskId: document.getElementById("taskId"),
    regenTaskId: document.getElementById("regenTaskId"),
    checkCapabilities: document.getElementById("checkCapabilities"),
    fillExample: document.getElementById("fillExample"),
    clearResponse: document.getElementById("clearResponse"),
    clearResponseTop: document.getElementById("clearResponseTop"),
    refreshKeyStatus: document.getElementById("refreshKeyStatus"),
    runSelfCheck: document.getElementById("runSelfCheck"),
    runtimeInfoText: document.getElementById("runtimeInfoText"),
    advancedSettings: document.getElementById("advancedSettings"),
    modeSwitch: document.getElementById("modeSwitch"),
    sendPrint: document.getElementById("sendPrint"),
    queryStatus: document.getElementById("queryStatus"),
    statusBar: document.getElementById("statusBar"),
    keyStatusText: document.getElementById("keyStatusText"),
    keyStatusMeta: document.getElementById("keyStatusMeta"),
    keyStatusPath: document.getElementById("keyStatusPath"),
    requestPreview: document.getElementById("requestPreview"),
    responsePreview: document.getElementById("responsePreview"),
    responseMeta: document.getElementById("responseMeta"),
    copyCurl: document.getElementById("copyCurl"),
    curlPreview: document.getElementById("curlPreview"),
    textContent: document.getElementById("textContent"),
    templateContent: document.getElementById("templateContent"),
    templateVariables: document.getElementById("templateVariables"),
    imageFile: document.getElementById("imageFile"),
    imageX: document.getElementById("imageX"),
    imageY: document.getElementById("imageY"),
    imageBase64: document.getElementById("imageBase64"),
    pdfFile: document.getElementById("pdfFile"),
    pdfDpi: document.getElementById("pdfDpi"),
    pdfBase64: document.getElementById("pdfBase64")
  };

  init();

  function init() {
    const savedQuickConfig = loadQuickConfig();
    state.uiMode = loadUiMode();
    applyUiMode(state.uiMode);
    refs.baseUrl.value = savedQuickConfig.baseUrl || window.location.origin;
    if (savedQuickConfig.printType) {
      refs.printType.value = savedQuickConfig.printType;
    }
    if (savedQuickConfig.protocol) {
      refs.protocol.value = savedQuickConfig.protocol;
    }
    state.lastPrintType = refs.printType.value || "tcp";
    refs.taskId.value = generateTaskId();
    applyExampleForMode("text");
    if (savedQuickConfig.address) {
      refs.address.value = savedQuickConfig.address;
    }
    updateAddressPlaceholder();
    updateCurlPreview();

    refs.experienceSwitch.addEventListener("click", onUiModeSwitch);
    refs.copyApiKey.addEventListener("click", onCopyApiKey);
    refs.modeSwitch.addEventListener("click", onModeSwitch);
    refs.regenTaskId.addEventListener("click", () => {
      refs.taskId.value = generateTaskId();
      updateCurlPreview();
    });
    refs.fillExample.addEventListener("click", () => {
      applyExampleForMode(state.mode);
      renderMessage("已填充可直接发送的测试样例，用于快速验证链路。", true);
      renderResponse({
        success: true,
        message: "本地测试样例已填充，可直接点击“发送打印请求”。",
        data: {
          mode: state.mode,
          type: refs.printType.value,
          address: refs.address.value,
          taskId: refs.taskId.value
        }
      });
      updateCurlPreview();
    });
    refs.clearResponse.addEventListener("click", onClearResponse);
    refs.clearResponseTop.addEventListener("click", onClearResponse);
    refs.refreshKeyStatus.addEventListener("click", loadRuntimeKeyStatus);
    refs.runSelfCheck.addEventListener("click", onRunSelfCheck);
    refs.baseUrl.addEventListener("change", () => {
      persistQuickConfig();
      loadRuntimeInfo();
      loadRuntimeKeyStatus();
    });
    refs.printType.addEventListener("change", () => {
      syncAddressWithPrintType();
      updateAddressPlaceholder();
      persistQuickConfig();
      updateCurlPreview();
    });
    refs.protocol.addEventListener("change", () => {
      persistQuickConfig();
      updateCurlPreview();
    });
    refs.address.addEventListener("input", persistQuickConfig);

    refs.checkCapabilities.addEventListener("click", onCheckCapabilities);
    refs.sendPrint.addEventListener("click", onSendPrint);
    refs.queryStatus.addEventListener("click", onQueryStatus);
    refs.copyCurl.addEventListener("click", onCopyCurl);

    [
      refs.baseUrl,
      refs.apiKey,
      refs.printType,
      refs.protocol,
      refs.address,
      refs.taskId,
      refs.textContent,
      refs.templateContent,
      refs.templateVariables,
      refs.imageBase64,
      refs.pdfBase64,
      refs.pdfDpi
    ].forEach((el) => {
      el.addEventListener("input", updateCurlPreview);
    });

    loadRuntimeKeyStatus();
    loadRuntimeInfo();
  }

  function onModeSwitch(evt) {
    const button = evt.target.closest(".mode-btn");
    if (!button) {
      return;
    }

    const mode = button.getAttribute("data-mode");
    if (!mode || mode === state.mode) {
      return;
    }

    if (state.uiMode === "newbie" && mode !== "text") {
      renderMessage("新手模式仅保留文本打印。切换到专家模式可使用全部能力。", false);
      return;
    }

    state.mode = mode;
    document.querySelectorAll(".mode-btn").forEach((item) => item.classList.remove("active"));
    document.querySelectorAll(".mode-panel").forEach((item) => item.classList.remove("active"));
    button.classList.add("active");
    document.querySelector(`[data-panel="${mode}"]`)?.classList.add("active");
    updateCurlPreview();
  }

  function onUiModeSwitch(evt) {
    const button = evt.target.closest("[data-ui-mode]");
    if (!button) {
      return;
    }

    const nextMode = button.getAttribute("data-ui-mode");
    if (!nextMode || nextMode === state.uiMode) {
      return;
    }

    applyUiMode(nextMode);
    persistUiMode(nextMode);
    if (nextMode === "newbie") {
      renderMessage("已切换到新手模式。页面已收敛为最少参数。", true);
    } else {
      renderMessage("已切换到专家模式。已展示全部调试能力。", true);
    }
  }

  function applyUiMode(mode) {
    state.uiMode = mode === "expert" ? "expert" : "newbie";
    document.body.classList.toggle("ui-mode-newbie", state.uiMode === "newbie");
    refs.modeNewbie.classList.toggle("active", state.uiMode === "newbie");
    refs.modeExpert.classList.toggle("active", state.uiMode === "expert");

    refs.experienceHint.textContent = state.uiMode === "newbie"
      ? "新手模式：默认最少参数，优先保证首单成功。"
      : "专家模式：开放模板/图片/PDF与完整调试能力。";

    if (state.uiMode === "newbie") {
      refs.advancedSettings.open = false;
      if (state.mode !== "text") {
        state.mode = "text";
        document.querySelectorAll(".mode-btn").forEach((item) => item.classList.remove("active"));
        document.querySelectorAll(".mode-panel").forEach((item) => item.classList.remove("active"));
        document.querySelector('.mode-btn[data-mode="text"]')?.classList.add("active");
        document.querySelector('[data-panel="text"]')?.classList.add("active");
      }
    }
  }

  function loadUiMode() {
    try {
      const raw = localStorage.getItem("simpleagent_ui_mode");
      return raw === "expert" ? "expert" : "newbie";
    } catch {
      return "newbie";
    }
  }

  function persistUiMode(mode) {
    try {
      localStorage.setItem("simpleagent_ui_mode", mode);
    } catch {
      // ignore
    }
  }

  async function onCopyApiKey() {
    const value = (refs.apiKey.value || "").trim();
    if (!value) {
      renderMessage("当前没有可复制的 API Key。", false);
      return;
    }

    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        await navigator.clipboard.writeText(value);
      } else {
        refs.apiKey.focus();
        refs.apiKey.select();
        document.execCommand("copy");
      }
      renderMessage("API Key 已复制到剪贴板。", true);
    } catch {
      renderMessage("复制失败，请手工复制 API Key。", false);
    }
  }

  async function onCheckCapabilities() {
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      if (!baseUrl) {
        renderMessage("请先填写 API Base URL。", false);
        return;
      }

      const response = await fetch(`${baseUrl}/api/capabilities`, {
        method: "GET",
        headers: buildHeaders(refs.apiKey.value)
      });
      const payload = await safeJson(response);
      renderResponse(payload);
      if (response.ok) {
        renderMessage("capabilities 检测完成。", true);
      } else {
        renderMessage(
          `capabilities 检测失败（HTTP ${response.status}）。${buildActionHint(extractErrorCode(payload), payload && payload.message ? payload.message : "")}`,
          false
        );
      }
    } catch (error) {
      renderResponse({
        success: false,
        message: "capabilities 请求异常",
        data: {
          error: String(error && error.message ? error.message : error)
        }
      });
      renderMessage(`capabilities 请求异常: ${error.message || error}`, false);
    }
  }

  async function loadRuntimeInfo() {
    refs.runtimeInfoText.textContent = "正在读取...";
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value) || window.location.origin;
      const response = await fetch(`${baseUrl}/api/runtime/info`, { method: "GET" });
      const payload = await safeJson(response);
      if (!response.ok || !payload || !payload.success || !payload.data) {
        refs.runtimeInfoText.textContent = "读取失败，请确认服务地址。";
        return;
      }

      const data = payload.data;
      state.strictMode = !!data.strictMode;
      refs.runtimeInfoText.textContent = [
        `Edition: ${data.edition || "Standard"}`,
        `服务: ${data.serviceBaseUrl || baseUrl}`,
        `StrictMode: ${data.strictMode ? "开启" : "关闭"}`,
        `重复策略: ${data.duplicateTaskIdPolicy || "Reject"}`
      ].join(" | ");
      updateCurlPreview();
    } catch {
      refs.runtimeInfoText.textContent = "读取失败，请确认服务状态。";
    }
  }

  async function loadRuntimeKeyStatus() {
    refs.keyStatusText.textContent = "正在读取运行密钥状态...";
    refs.keyStatusMeta.textContent = "-";
    refs.keyStatusPath.textContent = "-";

    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value) || window.location.origin;
      const response = await fetch(`${baseUrl}/api/runtime/key-status`, { method: "GET" });
      const payload = await safeJson(response);

      if (!response.ok || !payload || !payload.success || !payload.data) {
        refs.keyStatusText.textContent = `读取失败（HTTP ${response.status}）`;
        refs.keyStatusMeta.textContent = "请确认 Base URL 与服务状态。";
        refs.keyStatusPath.textContent = "-";
        return;
      }

      const data = payload.data;
      state.strictMode = !!data.strictMode;
      const sourceMap = {
        environment: "环境变量",
        file: "文件",
        configuration: "配置文件",
        none: "未找到"
      };
      const sourceText = sourceMap[data.keySource] || data.keySource || "未知";
      refs.keyStatusText.textContent = data.hasValidApiKey
        ? `已检测到有效 API Key（来源：${sourceText}，预览：${data.keyPreview || "N/A"}）`
        : "未检测到有效 API Key，请检查配置。";
      refs.keyStatusMeta.textContent = `StrictMode: ${data.strictMode ? "开启" : "关闭"} | 自动填充: ${data.canAutoFill ? "是" : "否"}`;
      refs.keyStatusPath.textContent = `key 文件: ${data.keyFilePath || "-"} | 存在: ${data.keyFileExists ? "是" : "否"}`;

      if (data.canAutoFill && data.apiKey && !refs.apiKey.value.trim()) {
        refs.apiKey.value = data.apiKey;
      }
      updateCurlPreview();
    } catch (error) {
      refs.keyStatusText.textContent = "读取运行密钥状态失败。";
      refs.keyStatusMeta.textContent = error && error.message ? error.message : String(error);
      refs.keyStatusPath.textContent = "-";
    }
  }

  async function onRunSelfCheck() {
    renderResponse({
      success: true,
      message: "正在执行一键自检...",
      data: {}
    });
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value) || window.location.origin;
      const response = await fetch(`${baseUrl}/api/runtime/self-check`, {
        method: "GET",
        headers: buildHeaders(refs.apiKey.value)
      });
      const payload = await safeJson(response);
      renderResponse(payload);

      if (!response.ok || !payload || !payload.success || !payload.data) {
        renderMessage(`一键自检失败（HTTP ${response.status}）。`, false);
        return;
      }

      const data = payload.data;
      if (data.recommended) {
        if (data.recommended.type) refs.printType.value = data.recommended.type;
        if (data.recommended.address) refs.address.value = data.recommended.address;
        if (data.recommended.protocol) refs.protocol.value = data.recommended.protocol;
        persistQuickConfig();
        updateCurlPreview();
      }

      const authCheck = Array.isArray(data.checks) ? data.checks.find((item) => item.key === "auth") : null;
      if (data.quickSmoke && data.quickSmoke.enabled) {
        if ((authCheck && !authCheck.ok) || data.quickSmoke.canAutoRun === false) {
          renderMessage("一键自检完成：鉴权未就绪，已跳过自动测试单。", false);
          refs.advancedSettings.open = true;
          return;
        }
        if (data.quickSmoke.autoRun) {
          await runQuickSmokePrint(baseUrl, refs.apiKey.value.trim(), data.quickSmoke, payload);
          return;
        }

        const shouldRunQuickSmoke = window.confirm("一键自检已通过。是否立即发送一张测试打印单并自动回查状态？");
        if (shouldRunQuickSmoke) {
          await runQuickSmokePrint(baseUrl, refs.apiKey.value.trim(), data.quickSmoke, payload);
          return;
        }

        renderMessage("一键自检通过。已填充推荐参数，未自动发送测试单。", true);
        return;
      }

      if (data.overallReady) {
        renderMessage("一键自检通过。已自动填充推荐参数，可直接发送打印。", true);
      } else {
        renderMessage("一键自检完成：存在可修复项，请根据建议调整。", false);
        refs.advancedSettings.open = true;
      }
    } catch (error) {
      renderResponse({
        success: false,
        message: "一键自检异常",
        data: {
          error: String(error && error.message ? error.message : error)
        }
      });
      renderMessage(`一键自检异常: ${error.message || error}`, false);
    }
  }

  async function runQuickSmokePrint(baseUrl, apiKey, quickSmoke, selfCheckPayload) {
    const smokeTaskId = generateTaskId();
    const request = {
      taskId: smokeTaskId,
      address: quickSmoke.address || "/tmp/simple_text.zpl",
      type: quickSmoke.type || "file",
      protocol: quickSmoke.protocol || "ZPL",
      content: quickSmoke.content || "^XA^FO40,40^A0N,30,30^FDSELF-CHECK^FS^XZ"
    };
    renderRequest(request);

    const sendResponse = await fetch(`${baseUrl}/api/print/text`, {
      method: "POST",
      headers: buildHeaders(apiKey),
      body: JSON.stringify(request)
    });
    const sendPayload = await safeJson(sendResponse);

    const statusDelayMs = toInt(quickSmoke.statusDelayMs, 250);
    if (statusDelayMs > 0) {
      await delay(statusDelayMs);
    }

    const statusResponse = await fetch(`${baseUrl}/api/print/status/${encodeURIComponent(smokeTaskId)}`, {
      method: "GET",
      headers: buildHeaders(apiKey)
    });
    const statusPayload = await safeJson(statusResponse);

    const merged = {
      selfCheck: selfCheckPayload,
      quickSmoke: {
        request,
        send: sendPayload,
        status: statusPayload
      }
    };
    renderResponse(merged);
    refs.taskId.value = smokeTaskId;
    updateCurlPreview();

    if (!sendResponse.ok || !sendPayload || !sendPayload.success) {
      const hint = buildActionHint(extractErrorCode(sendPayload), sendPayload && sendPayload.message ? sendPayload.message : "");
      renderMessage(`自检测试单发送失败。${hint}`, false);
      refs.advancedSettings.open = true;
      return;
    }

    if (statusResponse.ok && statusPayload && statusPayload.success) {
      renderMessage(`一键自检通过，已自动发送测试单并完成回查（taskId: ${smokeTaskId.slice(0, 8)}...）。`, true);
      return;
    }

    renderMessage("测试单已发送，但状态回查失败，请手动点击“查询任务状态”。", false);
    refs.advancedSettings.open = true;
  }

  async function onSendPrint() {
    if (state.isSubmitting) {
      renderMessage("请求发送中，请勿重复点击。", false);
      return;
    }

    let submittedTaskId = "";
    try {
      const request = await buildRequestByMode(state.mode);
      if (!request.ok) {
        renderMessage(request.message, false);
        return;
      }

      if (state.pendingTaskIds.has(request.body.taskId)) {
        renderMessage("该 taskId 正在提交中，请稍后重试或重置 taskId。", false);
        return;
      }

      const duplicateCheck = await checkTaskIdConflict(request.baseUrl, request.apiKey, request.body.taskId);
      if (duplicateCheck.conflict) {
        const nextTaskId = generateTaskId();
        refs.taskId.value = nextTaskId;
        updateCurlPreview();
        renderMessage(`taskId 已存在，已自动重置为新值（${nextTaskId.slice(0, 8)}...），请重新发送。`, false);
        return;
      }

      state.isSubmitting = true;
      submittedTaskId = request.body.taskId;
      state.pendingTaskIds.add(submittedTaskId);
      refs.sendPrint.disabled = true;

      const api = new window.AtomPrint(request.baseUrl, { apiKey: request.apiKey });
      let result;
      switch (state.mode) {
        case "text":
          result = await api.printRaw(request.body.address, request.body.content, request.body.type, request.body.protocol, { taskId: request.body.taskId });
          break;
        case "template":
          result = await api.printTemplate(
            request.body.address,
            request.body.templateContent,
            request.body.variables,
            request.body.type,
            request.body.protocol,
            { taskId: request.body.taskId }
          );
          break;
        case "image":
          result = await api.printImage(
            request.body.address,
            request.body.base64Image,
            request.body.x,
            request.body.y,
            request.body.type,
            request.body.protocol,
            { taskId: request.body.taskId }
          );
          break;
        case "pdf":
          result = await api.printPdf(
            request.body.address,
            request.body.base64Pdf,
            request.body.dpi,
            request.body.type,
            request.body.protocol,
            { taskId: request.body.taskId }
          );
          break;
        default:
          renderMessage("未知打印模式。", false);
          return;
      }

      renderRequest(request.body);
      renderResponse(result);
      if (result && result.success) {
        renderMessage("打印请求已发送。", true);
        persistQuickConfig();
      } else {
        const hint = buildActionHint(extractErrorCode(result), result && result.message ? result.message : "");
        const readabilityHint = buildReadabilityHint(result);
        renderMessage(`打印请求返回失败，请查看响应结果。${hint}${readabilityHint}`, false);
      }
      refs.taskId.value = request.body.taskId;

      const errorCode = extractErrorCode(result);
      if (errorCode === "TASK_ID_DUPLICATE" || (result && result.statusCode === 409)) {
        const nextTaskId = generateTaskId();
        refs.taskId.value = nextTaskId;
        renderMessage("taskId 重复，服务端已拒绝。已自动生成新 taskId，请重新发送。", false);
      } else if (result && result.success) {
        refs.taskId.value = generateTaskId();
      }

      updateCurlPreview();
    } catch (error) {
      const text = String(error && error.message ? error.message : error);
      if (text.toUpperCase().includes("TASK_ID_DUPLICATE")) {
        refs.taskId.value = generateTaskId();
        updateCurlPreview();
        renderMessage("taskId 重复，已自动生成新 taskId，请重新发送。", false);
        return;
      }

      renderResponse({
        success: false,
        message: "打印请求异常",
        data: {
          error: text
        }
      });
      renderMessage(`打印请求异常: ${text}`, false);
    } finally {
      state.isSubmitting = false;
      refs.sendPrint.disabled = false;
      if (submittedTaskId) {
        state.pendingTaskIds.delete(submittedTaskId);
      }
    }
  }

  async function checkTaskIdConflict(baseUrl, apiKey, taskId) {
    if (!baseUrl || !taskId) {
      return { conflict: false };
    }

    try {
      const response = await fetch(`${baseUrl}/api/print/status/${encodeURIComponent(taskId)}`, {
        method: "GET",
        headers: buildHeaders(apiKey)
      });

      // 查询到已有记录，说明 taskId 已被占用。
      if (response.status === 200) {
        return { conflict: true };
      }

      // 404 表示不存在，可直接使用。
      if (response.status === 404) {
        return { conflict: false };
      }

      // 鉴权失败或其它异常状态不阻断发送，交由主请求返回更明确的错误信息。
      return { conflict: false };
    } catch {
      return { conflict: false };
    }
  }

  async function onQueryStatus() {
    try {
      const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
      const apiKey = refs.apiKey.value.trim();
      const taskId = refs.taskId.value.trim();
      if (!baseUrl || !taskId) {
        renderMessage("查询状态需要 Base URL 和 taskId。", false);
        return;
      }

      const response = await fetch(`${baseUrl}/api/print/status/${encodeURIComponent(taskId)}`, {
        method: "GET",
        headers: buildHeaders(apiKey)
      });
      const payload = await safeJson(response);
      renderResponse(payload);
      if (response.ok) {
        renderMessage("任务状态查询成功。", true);
      } else {
        const readabilityHint = buildReadabilityHint(payload);
        renderMessage(
          `任务状态查询失败（HTTP ${response.status}）。${buildActionHint(extractErrorCode(payload), payload && payload.message ? payload.message : "")}${readabilityHint}`,
          false
        );
      }
    } catch (error) {
      renderResponse({
        success: false,
        message: "查询状态异常",
        data: {
          error: String(error && error.message ? error.message : error)
        }
      });
      renderMessage(`查询状态异常: ${error.message || error}`, false);
    }
  }

  async function buildRequestByMode(mode) {
    const baseUrl = normalizeBaseUrl(refs.baseUrl.value);
    const apiKey = refs.apiKey.value.trim();
    const body = {
      taskId: (refs.taskId.value || "").trim() || generateTaskId(),
      address: refs.address.value.trim(),
      type: refs.printType.value,
      protocol: refs.protocol.value
    };

    if (!baseUrl) {
      return { ok: false, message: "请填写 API Base URL。" };
    }
    if (state.strictMode && !apiKey) {
      return { ok: false, message: "请填写 API Key（StrictMode 默认开启）。" };
    }
    if (!body.address) {
      return { ok: false, message: "请填写打印机地址 Address。" };
    }

    if (mode === "text") {
      body.content = refs.textContent.value;
      if (!body.content.trim()) {
        return { ok: false, message: "文本打印内容不能为空。" };
      }
    }

    if (mode === "template") {
      body.templateContent = refs.templateContent.value;
      if (!body.templateContent.trim()) {
        return { ok: false, message: "模板内容不能为空。" };
      }
      const variableText = refs.templateVariables.value.trim() || "{}";
      try {
        const parsed = JSON.parse(variableText);
        if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
          return { ok: false, message: "变量 JSON 必须是对象结构。例: {\"Lot\":\"LOT-001\"}" };
        }
        body.variables = parsed;
      } catch {
        return { ok: false, message: "变量 JSON 格式错误。" };
      }
    }

    if (mode === "image") {
      const rawBase64 = (refs.imageBase64.value || "").trim();
      body.base64Image = rawBase64 || (await fileToBase64(refs.imageFile.files && refs.imageFile.files[0]));
      if (!body.base64Image) {
        return { ok: false, message: "图片模式需要上传图片文件或提供 base64Image。" };
      }
      body.x = toInt(refs.imageX.value, 0);
      body.y = toInt(refs.imageY.value, 0);
    }

    if (mode === "pdf") {
      const rawBase64 = (refs.pdfBase64.value || "").trim();
      body.base64Pdf = rawBase64 || (await fileToBase64(refs.pdfFile.files && refs.pdfFile.files[0]));
      if (!body.base64Pdf) {
        return { ok: false, message: "PDF 模式需要上传 PDF 文件或提供 base64Pdf。" };
      }
      body.dpi = toInt(refs.pdfDpi.value, 203);
    }

    return {
      ok: true,
      baseUrl,
      apiKey,
      body
    };
  }

  function applyExampleForMode(mode) {
    refs.address.value = getAddressPresetByType(refs.printType.value);
    updateAddressPlaceholder();

    if (mode === "text") {
      refs.textContent.value = "^XA^FO40,40^A0N,36,36^FDSimpleAgent Demo Text^FS^XZ";
      return;
    }

    if (mode === "template") {
      refs.templateContent.value = "^XA^FO30,30^A0N,30,30^FDLOT: {{Lot}}^FS^FO30,80^A0N,28,28^FDPN: {{PartNo}}^FS^XZ";
      refs.templateVariables.value = JSON.stringify(
        {
          Lot: "LOT-20260221-01",
          PartNo: "P-AX100"
        },
        null,
        2
      );
      return;
    }

    if (mode === "image") {
      refs.imageX.value = "0";
      refs.imageY.value = "0";
      refs.imageBase64.value = "";
      return;
    }

    if (mode === "pdf") {
      refs.pdfDpi.value = "203";
      refs.pdfBase64.value = "";
    }
  }

  function updateCurlPreview() {
    const baseUrl = normalizeBaseUrl(refs.baseUrl.value) || "http://127.0.0.1:5097";
    const apiKey = refs.apiKey.value.trim() || "your_api_key";
    const body = getBodyDraftForPreview();
    const lines = [
      `curl -X POST "${baseUrl}/api/print/${state.mode}" \\`,
      `  -H "Content-Type: application/json" \\`
    ];

    if (state.strictMode || refs.apiKey.value.trim()) {
      lines.push(`  -H "X-API-KEY: ${apiKey}" \\`);
    } else {
      lines.push(`  # StrictMode 已关闭，可省略 X-API-KEY \\`);
    }

    lines.push(`  -d '${JSON.stringify(body)}'`);
    refs.curlPreview.textContent = lines.join("\n");
  }

  function getBodyDraftForPreview() {
    const common = {
      taskId: (refs.taskId.value || "").trim() || "<task_id>",
      address: refs.address.value || "<printer_address>",
      type: refs.printType.value || "tcp",
      protocol: refs.protocol.value || "ZPL"
    };

    if (state.mode === "text") {
      return Object.assign(common, {
        content: refs.textContent.value || "^XA^FO40,40^FDHELLO^FS^XZ"
      });
    }

    if (state.mode === "template") {
      return Object.assign(common, {
        templateContent: refs.templateContent.value || "^XA^FD{{Name}}^FS^XZ",
        variables: safeParseObject(refs.templateVariables.value) || { Name: "Demo" }
      });
    }

    if (state.mode === "image") {
      return Object.assign(common, {
        x: toInt(refs.imageX.value, 0),
        y: toInt(refs.imageY.value, 0),
        base64Image: refs.imageBase64.value ? refs.imageBase64.value.slice(0, 24) + "..." : "<base64_image>"
      });
    }

    return Object.assign(common, {
      dpi: toInt(refs.pdfDpi.value, 203),
      base64Pdf: refs.pdfBase64.value ? refs.pdfBase64.value.slice(0, 24) + "..." : "<base64_pdf>"
    });
  }

  function renderRequest(payload) {
    refs.requestPreview.textContent = JSON.stringify(payload, null, 2);
  }

  function renderResponse(payload) {
    refs.responsePreview.textContent = JSON.stringify(payload, null, 2);
    updateResponseMeta(payload);
  }

  function onClearResponse() {
    refs.responsePreview.textContent = "等待请求...";
    refs.requestPreview.textContent = "{}";
    if (refs.responseMeta) {
      refs.responseMeta.textContent = "等待服务端响应时间戳...";
      refs.responseMeta.classList.remove("warn");
    }
    state.lastResponseTimestampMs = null;
    renderMessage("已清空响应结果。", true);
  }

  function updateResponseMeta(payload) {
    if (!refs.responseMeta) {
      return;
    }

    const timestamp = extractResponseTimestampUtc(payload);
    if (!timestamp) {
      refs.responseMeta.textContent = "服务端时间戳: 未提供（可能是本地拼装结果）。";
      refs.responseMeta.classList.add("warn");
      return;
    }

    const currentMs = Date.parse(timestamp);
    if (!Number.isFinite(currentMs)) {
      refs.responseMeta.textContent = "服务端时间戳格式异常。";
      refs.responseMeta.classList.add("warn");
      return;
    }

    const deltaText = state.lastResponseTimestampMs == null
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

    if (typeof payload.timestampUtc === "string" && payload.timestampUtc.trim()) {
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
          if (key === "timestampUtc" && typeof value === "string" && value.trim()) {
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
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ` +
      `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.` +
      `${pad(date.getMilliseconds(), 3)}`;
  }

  function renderMessage(message, success) {
    refs.statusBar.textContent = `${message} (${new Date().toLocaleTimeString()})`;
    refs.statusBar.classList.toggle("error", !success);
  }

  function buildHeaders(apiKey) {
    const headers = {
      "Content-Type": "application/json"
    };
    if (apiKey) {
      headers["X-API-KEY"] = apiKey;
    }
    return headers;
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

  function normalizeBaseUrl(value) {
    const raw = (value || "").trim();
    if (!raw) {
      return "";
    }
    return raw.replace(/\/+$/, "");
  }

  function generateTaskId() {
    if (window.crypto && typeof window.crypto.randomUUID === "function") {
      return window.crypto.randomUUID();
    }
    return "task-" + Math.random().toString(16).slice(2) + "-" + Date.now();
  }

  function toInt(value, fallback) {
    const parsed = Number(value);
    if (!Number.isFinite(parsed)) {
      return fallback;
    }
    return Math.trunc(parsed);
  }

  function safeParseObject(text) {
    try {
      const parsed = JSON.parse(text || "{}");
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        return parsed;
      }
      return null;
    } catch {
      return null;
    }
  }

  function extractErrorCode(result) {
    if (!result || typeof result !== "object") {
      return "";
    }
    if (result.errorCode) {
      return String(result.errorCode);
    }
    if (result.data && typeof result.data === "object" && result.data.errorCode) {
      return String(result.data.errorCode);
    }
    return "";
  }

  function buildReadabilityHint(result) {
    if (!result || typeof result !== "object") {
      return "";
    }

    const payload = result.data && typeof result.data === "object" ? result.data : null;
    const advice = payload && payload.advice && typeof payload.advice === "object" ? payload.advice : null;
    const recommendations = payload && Array.isArray(payload.recommendations) ? payload.recommendations : [];
    if (!advice && recommendations.length === 0) {
      return "";
    }

    const parts = [];
    if (advice) {
      const location = typeof advice.elementIndex === "number" ? `元素#${advice.elementIndex}` : "";
      const size = advice.suggestedMinWidthMm
        ? (advice.suggestedMinHeightMm
            ? `建议最小尺寸 ${advice.suggestedMinWidthMm}x${advice.suggestedMinHeightMm} mm`
            : `建议最小宽度 ${advice.suggestedMinWidthMm} mm`)
        : "";
      const summary = [location, size].filter(Boolean).join("，");
      if (summary) {
        parts.push(summary);
      }
    }

    if (recommendations.length > 0) {
      parts.push(recommendations.join(" "));
    }

    return parts.length > 0 ? ` ${parts.join(" ")}` : "";
  }

  function buildActionHint(errorCode, message) {
    const code = String(errorCode || "").toUpperCase();
    if (code === "TASK_ID_DUPLICATE") {
      return " 建议：点击“重置”生成新 taskId 后重试。";
    }
    if (code === "PRINTER_UNREACHABLE") {
      return " 建议：检查打印机 IP/端口；或先切换 type=file 验证链路。";
    }
    if (code === "INVALID_BASE64_IMAGE" || code === "INVALID_BASE64_PDF") {
      return " 建议：重新上传文件，避免手工复制损坏的 base64。";
    }
    if (code === "ADDRESS_REQUIRED") {
      return " 建议：填写打印机地址，例如 127.0.0.1:9100 或 /tmp/simple_text.zpl。";
    }
    if (code === "TASK_NOT_FOUND") {
      return " 建议：确认 taskId 是否正确，或先发送新的打印请求。";
    }
    if (code === "TASK_ID_REQUIRED") {
      return " 建议：点击“重置”自动生成 taskId。";
    }

    const msg = String(message || "").toLowerCase();
    if (msg.includes("unauthorized") || msg.includes("access denied")) {
      return " 建议：检查 API Key 是否正确。";
    }
    if (msg.includes("timeout")) {
      return " 建议：检查网络连通性，或稍后重试。";
    }

    return "";
  }

  async function onCopyCurl() {
    const value = refs.curlPreview.textContent || "";
    if (!value.trim()) {
      renderMessage("当前没有可复制的 cURL。", false);
      return;
    }

    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        await navigator.clipboard.writeText(value);
      } else {
        renderMessage("复制失败，请手工复制 cURL。", false);
        return;
      }
      renderMessage("cURL 已复制到剪贴板。", true);
    } catch {
      renderMessage("复制失败，请手工复制 cURL。", false);
    }
  }

  function updateAddressPlaceholder() {
    const preset = getAddressPresetByType(refs.printType.value);
    refs.address.placeholder = `示例: ${preset}`;
  }

  function syncAddressWithPrintType() {
    const current = (refs.address.value || "").trim();
    const previousPreset = getAddressPresetByType(state.lastPrintType);
    const nextPreset = getAddressPresetByType(refs.printType.value);
    if (!current || current === previousPreset) {
      refs.address.value = nextPreset;
    }
    state.lastPrintType = refs.printType.value;
  }

  function getAddressPresetByType(type) {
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

  function loadQuickConfig() {
    try {
      const raw = localStorage.getItem(QUICK_CONFIG_STORAGE_KEY);
      if (!raw) {
        return {};
      }

      const parsed = JSON.parse(raw);
      if (!parsed || typeof parsed !== "object") {
        return {};
      }

      return {
        baseUrl: typeof parsed.baseUrl === "string" ? parsed.baseUrl : "",
        printType: typeof parsed.printType === "string" ? parsed.printType : "",
        protocol: typeof parsed.protocol === "string" ? parsed.protocol : "",
        address: typeof parsed.address === "string" ? parsed.address : ""
      };
    } catch {
      return {};
    }
  }

  function persistQuickConfig() {
    try {
      const payload = {
        baseUrl: normalizeBaseUrl(refs.baseUrl.value || ""),
        printType: refs.printType.value || "tcp",
        protocol: refs.protocol.value || "ZPL",
        address: refs.address.value || ""
      };
      localStorage.setItem(QUICK_CONFIG_STORAGE_KEY, JSON.stringify(payload));
    } catch {
      // ignore
    }
  }

  function delay(ms) {
    return new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
  }

  function fileToBase64(file) {
    if (!file) {
      return Promise.resolve("");
    }
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => {
        const result = String(reader.result || "");
        const commaIndex = result.indexOf(",");
        if (commaIndex >= 0) {
          resolve(result.slice(commaIndex + 1));
          return;
        }
        resolve(result);
      };
      reader.onerror = () => reject(new Error("文件读取失败"));
      reader.readAsDataURL(file);
    });
  }
})();
