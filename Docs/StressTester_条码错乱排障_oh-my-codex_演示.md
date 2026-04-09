# StressTester 条码错乱排障（oh-my-codex 演示）

## 目标问题

`Tools/StressTester` 生成条码出现：错位、遮盖、残缺。

## 最短有效流程

1. 定位调用链：`StressTester -> LayoutRenderService`
2. 先复现：运行跨 DPI 测试，观察条码日志
3. 修复高风险点：
   - 模块宽度强行放大导致溢出
   - 条码绘制缺少硬边界裁剪
4. 再验证：`build + cross-dpi-test`

## 本次修复点（已落地）

文件：`WebAgent/Services/Layout/LayoutRenderService.cs`

1. `Draw1DMatrixOptimized`：
   - 模块宽度新增“容器可容纳上限”约束；
   - 当 `preferred > fit` 时自动降级并写 warning；
   - 增加元素边界 `ClipRect`，防止条码越界污染其他元素。

2. `Draw2DMatrixOptimized`：
   - 增加元素边界 `ClipRect`；
   - 使用统一的 `left/top/absWidth/absHeight` 进行定位，避免负偏移越界造成遮盖。

## 你可直接复用的命令

```bash
# 1) 构建
dotnet build Tools/StressTester/StressTester.csproj -v minimal

# 2) 运行跨 DPI 验证
dotnet Tools/StressTester/bin/Debug/net10.0/StressTester.dll --cross-dpi-test

# 3) 快速筛选“测试6 边界审计”结果
dotnet Tools/StressTester/bin/Debug/net10.0/StressTester.dll --cross-dpi-test | rg "测试 6|边界外深色像素|越界绘制|所有测试完成" -n
```

## 结果判定标准

1. 构建 0 error
2. 跨 DPI 测试全部完成（最后出现“所有测试完成 ✓”）
3. 条码超宽场景出现降级日志而不是渲染溢出：
   - `Barcode module width downgraded to fit container...`

## 后续建议（可选）

1. 增加“条码边界像素审计”测试（自动判定是否越界）。
2. 对超长条码内容给出预警策略（建议改内容长度或标签宽度）。
