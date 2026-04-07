# AtomLayout: 轻量级 AI 标签迁移工具 - 设计与行动方案

## 1. 技术选型评估 (Tech Evaluation)

### 1.1 Fabric.js 是否最优？
**答案：是的，对于本场景它是绝对的最优解。**

*   **理由**：
    1.  **对象模型 (Object Model)**：Canvas 原生只是像素，而 Fabric.js 提供了“对象”概念（矩形、文本、图片）。这对于标签设计（拖拽、缩放、旋转元素）是必须的。
    2.  **序列化 (Serialization)**：Fabric.js 原生支持 `toJSON()` 和 `loadFromJSON()`。这意味着你**无需自己设计 JSON 格式**，Fabric 的 JSON 结构可以直接作为我们的中间描述格式（稍作精简即可）。
    3.  **高性能**：处理几十个标签元素极其流畅，且拥有成熟的交互事件体系。

*   **替代品对比**：
    *   *Konva.js*：更适合复杂的图形特效，文本编辑能力稍弱于 Fabric。
    *   *PIXI.js*：专注于游戏渲染，太重。
    *   *原生 Canvas API*：开发难度极大，需手写拖拽逻辑，**强烈不推荐**。

---

## 2. 架构设计 (Architecture)

### 2.1 独立性与复用策略
为了满足 **“独立项目”** 且 **“复用 WebAgent 基础设施”** 的要求，采用 **纯静态 Web 应用 (Static Web App)** 架构。

*   **项目位置**：`/AtomLayout` (与 `AtomPrint` 平级，或在 `AtomPrint/Tools/LayoutEditor`)。
*   **运行模式**：它是纯 HTML/JS，不需要 .NET 后端。它可以部署在任何地方（Nginx, S3, 或者在 WebAgent 中作为一个静态目录托管）。
*   **通信**：通过 REST API 与 `WebAgent` (本地 `localhost:5056`) 进行打印和渲染交互。

### 2.2 目录结构 (极简主义)
```text
/Tools/LayoutEditor
├── index.html          # 单页应用入口
├── css
│   ├── industry-x.css  # [复用] 从 WebAgent 复制，保证风格统一
│   └── editor.css      # 编辑器特有样式 (Canvas容器, 工具栏)
├── js
│   ├── fabric.min.js   # 核心库 (CDN下载)
│   ├── i18n.js         # [复用] 从 WebAgent 复制
│   ├── core.js         # 编辑器核心逻辑 (Canvas初始化, 事件处理)
│   └── bridge.js       # 与 WebAgent API 通信的桥接层
└── assets              # 图标等资源
```

---

## 3. 功能演进路线 (Professional Roadmap)

为了对齐**斑马 (ZebraDesigner)** 等专业工具并实现“拍照即用”的构想，AtomEditor 必须具备以下核心功能集：

### 3.1 工业级核心编辑 (Core Editing)
*   **多对象类型支持**：
    *   **Text/Textbox**：支持自动换行、行间距调整、字体加粗/倾斜。
    *   **Barcode (1D)**：Code128 (工业标准), EAN-13, Code39 等。
    *   **QR Code / Data Matrix**：满足现代化追溯与紧凑型标签需求。
    *   **Shape**：直线、矩形（实心/空心）、边框粗细微调。
    *   **Graphic/Logo**：支持对图片进行二值化预览处理，确保打印不失真。
*   **精密辅助工具**：
    *   **磁力网格 (Grid Snap)**：对象自动吸附至网格点。
    *   **对齐与分布 (Align & Distribute)**：左/中/右对齐，水平/垂直等间距分布（工业设计的刚需）。
    *   **多选操作**：支持框选多个对象进行批量平移、属性修改或删除。
    *   **锁定对象**：防止误触底图或已完成的元素。

### 3.2 动态数据与变量 (Dynamic Data Brain)
*   **固定内容 (Fixed)**：静态文本或图形。
*   **业务变量 (Variables)**：通过 `{{name}}` 映射，链接至 WebAgent 的实时数据流。
*   **系统内置宏**：
    *   **时间/日期序列**：支持 YYYYMMDD, HHmmss 等多种工业格式转换。
    *   **流水号计数器 (Counter)**：支持自定义前缀、后缀、步长及“到期自动重置”。
*   **条码变量映射**：直接将变量绑定至条码内容，无需手动输入 ZPL。

### 3.3 AI 视觉迁移特有功能 (The Killer Feature)
*   **“临摹”模式 (Ghosting Mode)**：上传照片后自动设为 30% 透明度底图，并锁定在坐标 (0,0)。
*   **AI 智能标注建议**：照片上传后自动运行视觉分析，以淡黄色方框高亮可能的内容块，用户“一键点亮”即可转换为对象。
*   **OCR 直接捕获**：识别出的文本直接填充到对象的 `Content` 属性，减少录入。
*   **比例自适应**：AI 根据照片参考物估算边缘，自动调整 Canvas 的物理尺寸。

### 3.4 专业级基础设施 (Professional UX)
*   **撤销/重做 (Undo/Redo)**：全套状态栈管理。
*   **快捷键体系**：
    *   `Arrows` (方向键) 进行 1-pixel 或 1-mm 的微调。
    *   `Delete` 快速移除。
    *   `Ctrl+C/V` 实现快速对象复用。
*   **多单位切换**：支持 `mm` (公制)、`inch` (美制)、`dots` (原生) 的一键切换。

---

## 4. 行动计划 (Updated Action Plan)

### Step 1: 增强型 Canvas 集成 (Now)
*   [✓] 基础对象实例化。
*   [ ] 实现 Fabric.js 的对象吸附逻辑。
*   [ ] 增加多物体选择与组移动。

### Step 2: 属性面板深度化 (Priority)
*   **变量绑定 UI**：不仅是文本输入，增加“数据源”下拉选择。
*   **条码参数微调**：增加窄条宽度 (Narrow Bar Width) 和 比例 (Ratio) 设置。

### Step 3: 辅助工具栏 (Next)
*   添加顶部快速工具栏：左对齐、顶部对齐、水平均分、垂直均分。

### Step 4: AI 闭环与联调 (Final Phase)
*   对接真正的 Vision API。
*   实现“照片识别结果 -> Fabric 对象”的精确映射算法。

---

## 5. 设计理念：缩短“所见”到“所得”的距离

1.  **无损迁移**：客户的老标签照片就是最好的设计草图。
2.  **协议透明**：用户只需要关心 JSON 的逻辑，不需要关心是 ZPL 还是 TSPL。
3.  **零配置打印**：从网页点一下，现场打印机立刻出纸。

> **Industry Consultant Note:**
> 斑马的设计器赢在“标准化”，我们要赢在“智能化”和“迁移效率”。
