# AtomPrint 控件扩展协议 (v2.0)

作为架构师，为了方便未来快速添加控件（如：表格、特殊形状、动态数据源），请遵循本协议进行重构。

## 1. 控件定义结构 (Registry Entity)
任何新控件应定义为一个如下结构的 Object：

```javascript
{
  type: 'string',       // 唯一标识符，如 'barcode'
  icon: 'svg_path',     // 工具栏图标
  label: 'Display Name', // 显示名称
  
  // 核心：创建逻辑
  create: (props) => {
    // 返回一个 Fabric.js 对象/组
    return new fabric.Group([...]); 
  },
  
  // 核心：属性描述 (Schema)
  // UIManager 会根据此列表自动渲染右侧面板
  schema: [
    { key: 'left', label: 'X (mm)', type: 'number' },
    { key: 'text', label: 'Content', type: 'text', condition: (obj) => obj.type === 'text' },
    { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
  ]
}
```

## 2. 重构计划表
1. **[Core]** 解耦 `CanvasManager`：将 `addElement` 逻辑改为调用 `ControlRegistry.get(type).create()`。
2. **[UI]** 动态属性面板：`UIManager.updatePropertiesPanel` 循环遍历当前对象的 `schema` 列表，自动生成 HTML。
3. **[Event]** 统一动作分发：不再在每个按钮加 onClick，通过数据属性 `data-control="barcode"` 自动处理。
4. **[Dist]** 分发打包：编写极简 `dist.sh`。
