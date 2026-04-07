const translations = {
    zh: {
        // Navigation & Status
        nav_jobs: "作业执行",
        nav_assets: "设备资产",
        nav_designer: "标签设计",
        nav_logs: "打印日志",
        nav_extensions: "扩展特性",
        nav_modbus: "工业网桥",
        nav_debug: "接口调试",
        nav_maintenance: "系统维护",
        nav_about: "关于系统",
        status_online: "服务在线",

        // Auth
        auth_visitor: "访客",
        auth_guest: "游客",
        auth_admin: "管理员",
        auth_operator: "操作员",
        auth_title: "系统授权 (Auth)",
        auth_desc: "部分操作需要身份授权。访客模式仅供功能探索。",
        label_username: "账号 (Username)",
        label_password: "口令 (Password)",
        btn_login: "确认登入",
        btn_cancel: "取消",
        msg_no_permission: "权限不足：请登录管理账号",

        // Assets Tab
        stat_total_assets: "注册资产总数",
        stat_high_availability: "高可用集群数",
        stat_tcp_handles: "活跃 TCP 句柄",
        stat_availability: "预测可用性",
        card_device_monitor: "设备运行状态监控",
        btn_refresh: "刷新",
        th_name: "名称",
        th_group: "冗余组",
        th_address: "地址/端口",
        th_status: "运行状态",
        th_actions: "管理操作",
        card_add_device: "新增打印设备 (Register)",
        label_phys_address: "物理地址 (IP:Port / COM)",
        label_type: "类型",
        label_priority: "优先级 (0-99)",
        label_protocol: "主指令集",
        btn_sync_config: "同步配置",
        card_active_pool: "活动连接池 (Pool)",

        // Jobs Tab
        job_select_title: "作业方案选择",
        data_input_title: "数据录入矩阵",
        btn_execute: "下达指令",
        btn_preview: "实时预览",
        badge_waiting: "等待作业指令",
        msg_select_scenario: "请先选择一个业务作业场景",

        // Designer Tab
        card_tpl_editor: "指令模板编辑器",
        ph_tpl_name: "模板编码...",
        btn_save_plan: "保存方案",
        card_visual_preview: "可视化预览",

        // Logs Tab
        card_print_logs: "生产打印日志",
        ph_filter_tpl: "模板名称...",
        ph_filter_prn: "打印机...",
        ph_filter_keyword: "数据关键字...",
        btn_search: "检索",
        th_time: "发起时间",
        th_job: "作业场景",
        th_target: "物理执行端",
        th_snapshot: "数据快照",
        card_hw_health: "设备连接健康记录",
        th_event_type: "事件类型",
        th_summary: "状态摘要",
        th_diagnosis: "详细诊断",

        // Maintenance Tab
        card_diag_target: "诊断目标",
        label_select_printer: "选择打印机",
        card_terminal: "指令终端 (Terminal)",
        btn_send_text: "发送文本指令",
        btn_send_hex: "发送十六进制",
        btn_clear_console: "清空记录",
        card_maint_ops: "通用维护操作",
        btn_calibrate: "传感器校准",
        btn_reset: "恢复出厂设置",
        btn_clean_remind: "打印头清洁提醒",
        btn_reset_odometer: "重置里程计",
        card_health_report: "设备体检报告",
        btn_run_report: "一键深度体检报告",

        // Modbus & IO
        msg_fill_form: "请填入必要的信息",
        msg_edge_ready: "🚀 边缘触发器已就绪",
        msg_confirm_delete: "确定删除该项吗？",
        msg_select_mb_tpl: "请选择一个模板以管理其工业网桥变量映射",
        msg_no_params: "该模板无需外部输入参数",
        label_var_name: "变量名",
        label_reg_addr: "寄存器地址",
        label_length: "长度",
        label_action: "操作",

        // Logic Messages
        msg_select_printer: "请先选择打印机",
        msg_diagnosing: "正在执行深度诊断，请稍等...",
        msg_diag_ready: "深度诊断完成",
        msg_reset_confirm: "确定要恢复出厂设置吗？这可能会重启设备。",
        msg_clean_sent: "清洁提醒已发送至物理站点",
        msg_exec_ok: "指令已下达",
        msg_exec_fail: "执行失败: {0}",
        msg_comm_error: "通讯异常: {0}",

        // Editor Cockpit
        toolbar_new: "新建",
        toolbar_open: "打开",
        toolbar_save: "保存",
        toolbar_data: "数据",
        toolbar_undo: "撤销",
        toolbar_redo: "重做",
        toolbar_verify: "效验",
        toolbar_preview: "预览",
        toolbar_export: "导出 PDF",
        toolbar_smart: "✨ 智能辅助",

        // Alignment Tooltips
        align_left: "左对齐",
        align_center: "水平居中",
        align_right: "右对齐",
        align_top: "顶对齐",
        align_middle: "垂直居中",
        align_bottom: "底对齐",
        dist_h: "横向分布",
        dist_v: "纵向分布"
    },
    en: {
        // Navigation & Status
        nav_jobs: "Jobs",
        nav_assets: "Assets",
        nav_designer: "Templates",
        nav_logs: "Logs",
        nav_extensions: "Extensions",
        nav_modbus: "Modbus",
        nav_debug: "Debug",
        nav_maintenance: "Maintenance",
        nav_about: "About",
        status_online: "CLUSTER ONLINE",

        // Auth
        auth_visitor: "Visitor",
        auth_guest: "Guest",
        auth_admin: "Admin",
        auth_operator: "Operator",
        auth_title: "System Auth",
        auth_desc: "Operations require auth. Visitor mode is for exploration.",
        label_username: "Username",
        label_password: "Password",
        btn_login: "Login",
        btn_cancel: "Cancel",
        msg_no_permission: "Access Denied: Please login",

        // Assets Tab
        stat_total_assets: "Total Assets",
        stat_high_availability: "HA Clusters",
        stat_tcp_handles: "Active TCP Handles",
        stat_availability: "Predicted Availability",
        card_device_monitor: "Device Status Monitor",
        btn_refresh: "Refresh",
        th_name: "Name",
        th_group: "Group",
        th_address: "Address/Port",
        th_status: "Status",
        th_actions: "Manage",
        card_add_device: "Register New Device",
        label_phys_address: "Physical Address (IP:Port / COM)",
        label_type: "Type",
        label_priority: "Priority (0-99)",
        label_protocol: "Primary Protocol",
        btn_sync_config: "Sync Config",
        card_active_pool: "Active Connection Pool",

        // Jobs Tab
        job_select_title: "Execution Plans",
        data_input_title: "Data Input Matrix",
        btn_execute: "Execute",
        btn_preview: "Preview",
        badge_waiting: "Waiting for Job",
        msg_select_scenario: "Please select a production scenario first",

        // Designer Tab
        card_tpl_editor: "Template Editor",
        ph_tpl_name: "Template Code...",
        btn_save_plan: "Save Plan",
        card_visual_preview: "Visual Preview",

        // Logs Tab
        card_print_logs: "Production Logs",
        ph_filter_tpl: "Template Name...",
        ph_filter_prn: "Printer...",
        ph_filter_keyword: "Keyword...",
        btn_search: "Search",
        th_time: "Timestamp",
        th_job: "Job Context",
        th_target: "Physical Target",
        th_snapshot: "Data Snapshot",
        card_hw_health: "Hardware Health Logs",
        th_event_type: "Event Type",
        th_summary: "Summary",
        th_diagnosis: "Diagnosis",

        // Maintenance Tab
        card_diag_target: "Diagnostics Target",
        label_select_printer: "Select Printer",
        card_terminal: "Terminal (REPL)",
        btn_send_text: "Send Text",
        btn_send_hex: "Send HEX",
        btn_clear_console: "Clear Console",
        card_maint_ops: "Maintenance Actions",
        btn_calibrate: "Calibrate",
        btn_reset: "Factory Reset",
        btn_clean_remind: "Clean Printhead",
        btn_reset_odometer: "Reset Odometer",
        card_health_report: "Device Health Report",
        btn_run_report: "One-click Deep Scan",

        // Modbus & IO
        msg_fill_form: "Please fill in all required info",
        msg_edge_ready: "🚀 Edge Trigger Ready",
        msg_confirm_delete: "Are you sure you want to delete this?",
        msg_select_mb_tpl: "Select a template to manage Modbus mappings",
        msg_no_params: "This template has no parameters",
        label_var_name: "Var Name",
        label_reg_addr: "Reg Address",
        label_length: "Length",
        label_action: "Action",

        // Logic Messages
        msg_select_printer: "Please select a printer first",
        msg_diagnosing: "Running deep diagnostics, please wait...",
        msg_diag_ready: "Deep diagnostics finished",
        msg_reset_confirm: "Are you sure you want to factory reset? This may reboot the device.",
        msg_clean_sent: "Cleaning reminder sent to physical terminal",
        msg_exec_ok: "Command executed successfully",
        msg_exec_fail: "Execution failed: {0}",
        msg_comm_error: "Communication error: {0}",

        // Editor Cockpit
        toolbar_new: "New",
        toolbar_open: "Open",
        toolbar_save: "Save",
        toolbar_data: "Data",
        toolbar_undo: "Undo",
        toolbar_redo: "Redo",
        toolbar_verify: "Verify",
        toolbar_preview: "Preview",
        toolbar_export: "Export PDF",
        toolbar_smart: "✨ Smart Assist",

        // Alignment Tooltips
        align_left: "Align Left",
        align_center: "Align Center",
        align_right: "Align Right",
        align_top: "Align Top",
        align_middle: "Align Middle",
        align_bottom: "Align Bottom",
        dist_h: "Distribute Horizontally",
        dist_v: "Distribute Vertically"
    }
};

let currentLang = localStorage.getItem('bt_lang') || 'zh';

/**
 * 设置系统当前语言
 * @param {string} lang 语言代码 ('zh' 或 'en')
 */
function setLanguage(lang) {
    currentLang = lang;
    localStorage.setItem('bt_lang', lang);
    applyTranslations();
    
    // 联动触发 app.js 中的局部刷新函数，确保动态渲染的内容也能同步刷新
    if (typeof refreshDynamicContent === 'function') {
        refreshDynamicContent();
    }
}

/**
 * 获取翻译词条 (带有参数替换功能)
 * @param {string} key 词条 Key
 * @param  {...any} args 替换参数 {0}, {1}...
 */
function T(key, ...args) {
    const t = translations[currentLang];
    let msg = (t && t[key]) || key;
    if (args.length > 0) {
        args.forEach((arg, i) => {
            msg = msg.split('{' + i + '}').join(arg);
        });
    }
    return msg;
}

/**
 * 遍历并应用页面所有包含 data-i18n 属性的标签内容
 */
function applyTranslations() {
    const t = translations[currentLang];
    if (!t) return;

    document.querySelectorAll('[data-i18n]').forEach(el => {
        const key = el.getAttribute('data-i18n');
        if (t[key]) {
            if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') {
                el.placeholder = t[key];
            } else {
                el.innerText = t[key];
            }
        }
    });
}
