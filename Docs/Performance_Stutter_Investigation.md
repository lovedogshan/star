# 主场景周期卡顿排查

本轮在 Assets/rougetrade1_0demo.unity 中进入 Play，3 名员工处于 MyRambleTask，空间站网格为 75×41。没有打开指挥或仓储面板。结束后退出 Play 并关闭本轮启动的 Profiler。

## 实测证据

- 一次 25 秒采样覆盖 18842 帧，最长帧 20.424 ms，PlayerLoop 最大 17.628 ms。
- 后续详细采样记录到一帧 19.149 ms，其中 GarbageCollector.CollectIncremental 为 16.811 ms，内层 GC.Collect 为 5.174 ms。内层耗时包含在外层，不能相加。
- 同时有约 589 ms 的 EditorLoop 帧；另一次执行测试代码附近出现约 591 ms 的 UnitySynchronizationContext.ExecuteTasks 帧。它们包含编辑器/工具开销，不能用作游戏逻辑卡顿的结论。
- 本轮尚未稳定复现用户描述的全部周期性停顿。已证实存在 GC 尖峰和慢速不可达寻路，不能据此宣布所有卡顿均已消除。

## 已修改

- FindPath：开放/关闭集合成员判断改为 HashSet；邻居列表由搜索实例复用，避免每展开一个格子创建 List 及其数组。重置起点代价，保留原路线输出接口。
- GridMovementDriver：复用路径验证的 RaycastHit2D 数组。
- StockpileZoneTaskGenerator：复用过期重试列表、候选仓储列表与路径搜索器；候选格使用值类型，仅为最终目标创建 Destination。员工到源物资的可达性只检查一次，不对每个候选仓储格重复检查。
- CommandOverlayController：任务列表仅在指令集合变化时重建，复用过期标记列表；员工列表刷新限制为每 0.25 秒。
- SelectionInspectorController：移除选中仓储时每秒 Resources.FindObjectsOfTypeAll/FindObjectsOfType 扫描；改为打开时或手动点击“刷新物品列表”。数量与禁止文字仅在变化时更新。
- CargoForbiddenIndicator：未显示红叉时不再每帧查找摄像机。
- ScheduleSystem：缺失 Timesystem 时每 5 秒再尝试寻找，避免每帧全场景查找。

## 验证

- Unity 编译无错误。
- 同一个 50×50 测试网格，10 次不可达路线查询从 102.74 ms 降至 22.45 ms，约减少 78%。这是单独的算法测试，不能等同于整游戏帧率提高 78%。
- 240 次随机路线查询与独立 BFS 可达性结果一致，检查了合法路径、重复查询和动态阻挡。
- 43 项搬运与选择集成检查通过，结果见 Temp/Hauling/integration-results.txt。

## 后续复测方法

重新 Play 主场景且关闭 Profiler 的 Deep Profile，观察原卡顿是否还存在。若仍出现，在 CPU Profiler Timeline 中暂停到卡顿帧，分别检查 PlayerLoop、GC、EditorLoop、物理和寻路调用。不要只用总 FPS 或开启工具时的单帧结果归因。

临时采样详情：Temp/Hauling/stutter-baseline.txt、stutter-after.txt、stutter-details.txt。Temp 会被 Unity 清理。

## 2026-11-03：再次出现长时间运行卡顿

本轮继续在主场景无点击、3 名员工闲逛的情况下使用 CPU Profiler，Deep Profile 关闭。

### 新定位到的问题与修复

- `Person.TryMoveSafely` 每次移动分配 `RaycastHit2D[16]`，Profiler 记录每次 608 字节；改为每个人持有并复用数组，同时缓存碰撞体与搬运组件。补齐运行时自动添加 PersonCarry 后的缓存引用。
- `MyRambleAction` 选择闲逛目标时使用 `OverlapCircleAll` 分配数组；改为复用命中缓冲区。
- `PersonCarry` 原先每帧在玩家上查询不存在的 Person；改为 Awake 缓存，并在 PlayerInteractor 复用搬运组件引用。
- 主摄像机默认 `Physics2DRaycaster` 使用分配式检测，并在无 Renderer 的碰撞体上创建缺失组件诊断对象，记录到逐帧 630 字节分配。主场景换为 `BufferedPhysics2DRaycaster`，复用可增长命中数组，使用 TryGetComponent；保留世界点击、遮罩、显示器坐标和 Renderer/SortingGroup 排序。
- 未停靠时仍发布空间站到货舱的任务，3 个不可执行任务被反复检查并分配区域路线查询容器。发布和领取时过滤未停靠跨区运输，船内到同船货舱仍然允许；同区域 CanTravel 提前返回。
- 编辑器原来不限制帧率，实测约 970 帧/秒；即使游戏分配已减少，UI Toolkit/IMGUI 的约 736 字节逐帧分配仍被放大。GameManager 增加默认 120 FPS 上限，可在 Inspector 的 Frame Rate Limit 调整；退出 Play 恢复进入前的上限。不改变 Time.timeScale 或人员移动速度。

### 长时采样方法

新增仅编辑器使用的 `Tools → Performance → Capture 3 Minutes`。只在手动启动后采集，保存到 `Temp/Stutter/long-run.txt`；统计游戏 PlayerLoop、EditorLoop、GC 与最多 24 个慢帧明细。一个编辑器帧可能包含多个 PlayerLoop，因此按段累加；记录漏采帧数，不以最近 300 帧代替整个运行时段。

完成逐帧分配修复但尚未限帧时，连续 180 秒捕获 174738 帧，漏采 0。仍有 10 个 GC 慢帧（PlayerLoop 16.9～24.5 ms，GC 最大 23.6246 ms）。另有一次 539.8 ms 帧，538.9 ms 位于工具调用对应的 UnitySynchronizationContext.ExecuteTasks；EditorLoop 最大 556.8 ms。不能把工具执行帧认定为游戏自身卡顿，也不能把限帧前的运行描述为完全无 GC。

应用默认 120 FPS 上限后，从重新进入 Play 的正常服务状态连续采样 180 秒，共 21508 帧，漏采 0；PlayerLoop 最大 2.627 ms，超过 16.67/33.33 ms 的帧均为 0，未记录到 GC 耗时峰值。PlayerLoop 内总分配约 25.25 MB（含 Unity UI/IMGUI 和编辑器附带路径），并非零分配；EditorLoop 最大 538.647 ms，包含调试工具开销。该时段未复现周期性游戏逻辑卡顿。结束后退出 Play、关闭 Profiler，恢复进入前的帧率设置。

### 回归检查

- 43 项搬运检查、54 项货舱交易检查通过，编译无错误。
- 35 个屏幕坐标、43 个碰撞体命中结果与原 Physics2DRaycaster 一致（对象、排序层级、世界位置、距离）；100 次重复检测复用同一数组，空事件遮罩不产生命中。
- 未停靠时不发布站外装船任务；同船内部仍可选货舱为目的地；闲置主场景待领取货运任务为 0。
- 回归详情：`Temp/Stutter/raycaster-checks.txt`、`Temp/Stutter/undocked-checks.txt`。运行采样只代表该场景与时段，不能推断所有地图、员工规模和显卡上的性能。
