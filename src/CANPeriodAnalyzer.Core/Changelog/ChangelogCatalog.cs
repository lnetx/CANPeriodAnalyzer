namespace CANPeriodAnalyzer.Core.Changelog;

/// <summary>
/// 变更履历目录。新增版本时在 <see cref="All"/> 顶部插入一条即可；
/// 「首次启动弹窗」与「使用说明」都从这里取数据，避免两处维护。
/// </summary>
public static class ChangelogCatalog
{
    public static IReadOnlyList<ReleaseNote> All { get; } =
    [
        new ReleaseNote(
            AppInfo.Version,
            "列式索引重构版",
            "把「每帧一个对象」换成「列式索引 + 按需物化」，同时修复分析链路上的若干缺陷。",
            [
                new ReleaseNoteGroup("架构重构", [
                    "拆分为 Core / ViewModels / WpfApp / Tests 四层，界面与业务解耦，核心逻辑可独立测试",
                    "引入列式索引：基础列 16 B/帧，经典帧约 24 B/帧，16 字节 CAN FD 约 39 B/帧，不再有每帧对象",
                    "原始帧流水与违规清单改为虚拟列表，千万帧也只物化屏幕上可见的几十行",
                    "规则表与汇总表保留 ObservableCollections 同步视图，增删改即时反映",
                ]),

                new ReleaseNoteGroup("分析引擎", [
                    "一次列扫描得出最小/最大/平均周期与超差数，取消原来的二次全量重算",
                    "修复「全部周期为 0 ms 时最小值显示为 1.79E+308」的哨兵值缺陷",
                    "周期统计状态改为扁平数组并按文件分段重置，多文件之间不会误算周期",
                    "违规记录改为结构数组存储，点击溯源用行号 + 二分定位，不再线性扫描全部帧",
                ]),

                new ReleaseNoteGroup("报文解析", [
                    "ASC 改为字节级流式解析，每行零字符串分配；支持经典 ASC、Vector CANoe 12.x CANFD 与周立功方言",
                    "支持相对时间戳累加、CRLF 与文件末尾无换行、负时间戳与乱序行",
                    "BLF 解析直接写入列：修复 FD 载荷偏移常量不一致导致 64 字节帧静默丢数据",
                    "修复 BLF 提前结束读取时非托管对象未释放的泄漏，补齐扩展帧标志与通道号截断处理",
                ]),

                new ReleaseNoteGroup("界面与交互", [
                    "恢复 Material 风格文件下拉框，支持在下拉项上直接移除文件",
                    "进度条改为圆角样式；分析进度改为按文件大小加权，多文件时单调推进不再来回跳",
                    "分析进度与状态栏更新统一回到 UI 线程，消除进度条一顿一顿的现象",
                    "选中超差记录后，底部原始报文会自动滚动并高亮定位",
                    "超差清单按当前选中的「通道 + CAN ID」收敛，并显示当前范围与条数",
                    "新增应用图标",
                ]),

                new ReleaseNoteGroup("健壮性", [
                    "规则输入非法 CAN ID 或重复 ID 时给出提示，不再抛异常或静默漏算",
                    "CSV 导出对含逗号/引号的字段做转义，文件名带逗号也不会错列",
                    "新增 91 个单元测试，覆盖列式内核、解析方言、周期算法、过滤器与界面集合契约",
                ]),
            ]),

        new ReleaseNote(
            "1.0.3",
            "多文件与通道隔离",
            "支持多文件批量分析，并按通道隔离同 ID 的周期统计。",
            [
                new ReleaseNoteGroup("功能", [
                    "多文件批量导入与文件过滤下拉框，违规与原始帧按来源文件筛选",
                    "汇总报告、违规清单、CSV 导出新增「通道」与「来源文件」列",
                    "同 CAN ID 在不同物理通道上独立追踪周期，互不干扰",
                ]),
            ]),

        new ReleaseNote(
            "1.0.1 / 1.0.2",
            "首个发布版本",
            "支持 ASC / BLF 双格式与流式周期检查。",
            [
                new ReleaseNoteGroup("功能", [
                    "ASC / BLF 双格式解析，兼容 Vector 与周立功 BLF",
                    "流式周期分析引擎与超差判定",
                    "违规秒级溯源：汇总 → 违规清单 → 原始帧高亮联动",
                    "CSV 报告导出与检查规则持久化",
                ]),
            ]),
    ];

    /// <summary>当前版本对应的履历（找不到时回退到最新一条）。</summary>
    public static ReleaseNote Current =>
        All.FirstOrDefault(note => note.Version == AppInfo.Version) ?? All[0];
}
