namespace ZL.Print.Contracts
{
    /// <summary>
    /// 工业网桥 Modbus 寄存器常量定义。
    /// 采用“前数据、后控制”的布局，保障 PLC 数据块拷贝的连续性。
    /// </summary>
    public static class ModbusConstants
    {
        // --- 数据映射区 (Data Area) ---
        // 建议 40001 - 40090，保留 90 个寄存器用于变量存储（如長字符串序列号等）
        public const int DataStart = 40001;
        public const int DataEnd = 40090;

        // --- 系统控制区 (System Control Area) ---
        // 将控制位放在数据区之后，方便 PLC 使用 BLKMOV 等指令连续写入数据而不被控制位中断
        public const int ControlTrigger = 40091;   // 40091: 打印触发位 (写入1触发)
        public const int ControlStatus = 40092;    // 40092: 状态反馈位 (1:成功, 2:缺纸, 3:故障)
        public const int ControlTemplate = 40093;  // 40093: 模板选择索引 (0-N)

        // --- 核心限制 ---
        public const int MaxRegister = 40100;      // 当前支持的最大寄存器地址
        public const int RegisterPoolSize = 100;   // 内部数组大小 (0-99 索引映射 40001-40100)
        public const int AddressBase = 40001;      // Modbus 寻址基准
    }
}
