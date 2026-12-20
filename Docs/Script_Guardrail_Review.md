# 脚本护栏审查

审查日期：2026-12-04。

## 范围与结论

本次扫描项目自有脚本目录 `Assets/Script`、`Assets/AiScript`、`Assets/Editor`，共 140 个 C# 文件、20,589 行；深入核对交易、搬运、导航、停靠、战斗、UI、配置读写和场景配置工具。第三方插件不纳入深入审查。

项目有基础护栏，交易、搬运的新代码比旧战斗和配置代码完整。但目前主要保护正常流程，对对象销毁、状态中断、错误配置和长期运行的保护不足。不能据此认定所有脚本已安全。

仅新增本报告，未修改运行时代码、场景、预制体或玩家配置。本次没有执行 Unity Play、完整编译或 Player Build；结论主要来自静态控制流核对，以及隔离运行的 C# 源码检查。下面的风险按触发条件描述，不把潜在问题当成已经在主场景复现的问题。

P1：优先修复，会阻断构建、交易收尾或主要玩法。P2：随后修复，会造成异常、中断、资源增长或特定配置下的错误。

## 优先问题

### 1. P1：运行时代码引用编辑器程序集

- 位置：[Attack.cs:4](D:/unityProject/star-main/Assets/Script/Attack.cs:4)、[WeaponSlot.cs:6](D:/unityProject/star-main/Assets/Script/InventoryScript/WeaponSlot.cs:6)。
- 两个文件无条件引用 `UnityEditor`，又位于运行时目录。项目没有把这些文件隔离到编辑器程序集。
- 后果：编辑器内能 Play，不代表可以构建 Player；Player 编译不提供这些编辑器 API。
- 建议：移除未使用的编辑器引用；确需使用的编辑器逻辑移入 Editor 或使用编译条件隔离。最后执行实际 Player Build。

### 2. P1：订单货物缺失后，取消也可能无法结束

- 位置：[CargoTradeOrder.cs:54](D:/unityProject/star-main/Assets/Script/Shopscript/CargoTradeOrder.cs:54)、[CargoTradeOrder.cs:82](D:/unityProject/star-main/Assets/Script/Shopscript/CargoTradeOrder.cs:82)。
- 订单检测到实体数量少于约定数量后提示取消；但取消只切换到 Returning，仍要求原始 Quantity 全部退回才能完成。
- 例子：购买 10 件，运输中销毁 1 件；剩余 9 件全部退回后仍达不到 10 件，订单一直处于退货状态。
- 后果：资金和容量预留无法正常释放；[DockableShip2D.cs:93](D:/unityProject/star-main/Assets/Script/Station/DockableShip2D.cs:93) 又禁止有活动订单的飞船起飞。
- 此外，货物 OnDisable/数量变化没有直接触发订单进度更新，丢失提示可能延迟到下一次交付或取消。
- 建议：增加货损终止策略，明确剩余实体退回、损失由谁承担、应退金额及所有锁的释放；货物和货舱销毁时主动通知订单。不能简单按原价退款，否则可能复制价值。

### 3. P1：跨区域任务被当前区域的寻路检查误拒绝

- 位置：[JobSystem.cs:335](D:/unityProject/star-main/Assets/Script/AI/Jobs/JobSystem.cs:335)、[PersonNavigation.cs:99](D:/unityProject/star-main/Assets/Script/AI/Core/PersonNavigation.cs:99)。
- CargoTransportTask 使用 AnyRegionId，并在 CanAssignTo 中检查区域间通道。但自然派工又对 AnyRegionId 任务调用 CanReach；该函数只使用小人当前区域的网格，直接转换目标世界坐标，没有走跨区通道规划。
- 后果：另一侧明明有通道的货物，可能被当作当前网格不可达而跳过，出现自动不搬、手动指派却可以搬的差异。
- 建议：让精确可达性检查携带目标区域并调用区域路线规划，或仅对确认同区域的目标做当前网格检查。
- 验证缺口：[CargoMotionVerification.cs:67](D:/unityProject/star-main/Assets/Editor/CargoMotionVerification.cs:67) 使用 AssignPlayerCommand，绕过上述自然派工筛选，因此不能覆盖这一问题。

### 4. P2：作息暂停会把已经中止释放的搬运任务重新启用

- 位置：[AiBehavior.cs:307](D:/unityProject/star-main/Assets/Script/AI/AiBehavior.cs:307)、[CargoTransportSystem.cs:206](D:/unityProject/star-main/Assets/Script/Station/CargoTransportSystem.cs:206)。
- 作息不允许工作时设置 IsStop，触发 CargoTransportTask.Pause → AbortSafe，放下货物并释放预留；调用方随后又把 abort 覆盖为 stop。恢复工作时将它改成 start，但没有重新建立运输上下文。
- 后果：旧任务可能带着已释放的容量、空的双手和旧动作索引恢复执行，造成搬运失败、重复重试；同时系统可能已为掉落货物建立新任务。
- 建议：统一暂停协议。运输任务要么保持上下文暂停，要么完整取消并在恢复后重新派工；禁止把已终止任务恢复为 start。

### 5. P2：分堆运输后仍依赖原始货堆存活

- 位置：[CargoTransportSystem.cs:38](D:/unityProject/star-main/Assets/Script/Station/CargoTransportSystem.cs:38)。
- 即使任务已经拾取出独立实体，Update 仍因 Source 被销毁而中止它。
- 例子：员工 A 从大堆取走一部分；员工 B 取走剩余原堆并存入目标，与其他堆合并后原对象被销毁；A 手里的货仍有效，但 A 的任务被中止。
- 后果：正常运输被错误打断，货物掉落后需重试。
- 建议：拾取前检查 Source，拾取后检查实际 CarriedCargo 和所属任务，避免把来源对象当成全程存活条件。

### 6. P2：起飞没有检查普通搬运及正在通道内的人

- 位置：[DockableShip2D.cs:90](D:/unityProject/star-main/Assets/Script/Station/DockableShip2D.cs:90)。
- BeginTakeoff 检查停靠状态、停靠点和活动交易；没有检查普通自动装货、通道占用及员工是否已经登船。
- 后果：正常装货或过门过程中起飞会关闭通道，运输中断，员工可能留在站内或通道途中。不能从这段代码直接断言一定瞬移。
- 建议：起飞前设置离港阶段，停止接收新的跨船任务，等待或取消现有任务，并等通道清空；明确留站人员的处理规则。

### 7. P2：长路径护栏会返回不完整的“成功路径”

- 位置：[FindPath.cs:69](D:/unityProject/star-main/Assets/Script/AI/FindPath/FindPath.cs:69)、[FindPath.cs:121](D:/unityProject/star-main/Assets/Script/AI/FindPath/FindPath.cs:121)。
- 路径从终点向起点回溯，达到 500 个节点即停止；上层不检查是否回溯到起点，直接返回 true。
- 隔离检查：以项目实际 FindPath.cs、PathNode.cs 配合简单网格/Unity 数学桩运行，从 0 走到 601，结果为 success=True、500 个路点、第一个路点=102，正确的首步应为 1。
- 后果：起点到第一个路点之间的有效路径被丢弃，移动器可能沿直线切过障碍或失败。这不是直接设置坐标的瞬移证据。
- 建议：回溯不完整时明确失败，或返回从起点开始的正确分段；搜索耗时预算与路径长度限制应分开。

### 8. P2：公共入库接口可以绕过到货位置检查

- 位置：[CargoInventoryArea.cs:212](D:/unityProject/star-main/Assets/Script/Station/CargoInventoryArea.cs:212)、[CargoInventoryArea.cs:218](D:/unityProject/star-main/Assets/Script/Station/CargoInventoryArea.cs:218)。
- TryDepositAtSlot 检查同区域、货物到格子距离；但 ICargoInventory 暴露的 TryDeposit 直接进入 DepositInternal，后者会重新设置区域、父级和格子坐标。
- 后果：未来调用统一库存接口时，可以在远处直接把现有货物放进货舱，绕过物理运输约束。
- 当前员工和玩家交付使用 AtSlot；生成商品和初始化使用 TryDeposit。因此这是接口边界缺口，不是当前搬运瞬移的已复现原因。
- 建议：区分实体交付、初始登记、新增生产实体三种入口，交付入口统一校验到达位置；生成入口明确限制用途。

### 9. P2：数量和配置护栏未覆盖溢出、非法浮点和运行时赋值

- 位置：[CargoInventoryArea.cs:122](D:/unityProject/star-main/Assets/Script/Station/CargoInventoryArea.cs:122)、[CargoInventoryArea.cs:148](D:/unityProject/star-main/Assets/Script/Station/CargoInventoryArea.cs:148)、[currency.cs:27](D:/unityProject/star-main/Assets/Script/currency.cs:27)。
- SlotCount 使用 Max(1, columns)，SlotPosition 却直接除以 columns。外部脚本赋 columns=0 后仍会除零；Inspector 的 Min 属性不能替代运行时约束。
- Used + ReservedCount + count 使用 int 运算。隔离检查确认 100 + int.MaxValue 变成 -2147483549，容量比较会漏过这一项；后续格子/重量检查仍可能阻止入库，本次没有证明完整超量入库。
- Money setter 不验证非负/有限值；容量、重量等字段也没有统一拒绝 NaN/Infinity 的入口。TryReserve 对交易金额本身已有有限值检查，但不能保护任意外部 Money 赋值。
- 建议：容量比较使用 long 或安全减法，统一规范化布局参数，所有重量/金额入口拒绝非法浮点；减少可任意写入的公共状态字段。

### 10. P2：战斗代码有明确空引用和对象生命周期缺口

- [TurretFire.cs:86](D:/unityProject/star-main/Assets/Script/TurretFire.cs:86)：FixedUpdate 中直接取 GameObject.Find("Enemy").transform；敌人不存在时会重复异常。
- [TurretFire.cs:180](D:/unityProject/star-main/Assets/Script/TurretFire.cs:180)：实例化子弹后却对 shell 预制体取组件设置所属船列表，没有初始化刚生成的实例。
- [Attack.cs:60](D:/unityProject/star-main/Assets/Script/Attack.cs:60)：射线没击中时直接访问 hit.collider.gameObject；NPC 分支也绕过 attackCooldown，命中条件成立可每帧发射。
- [bullet.cs:16](D:/unityProject/star-main/Assets/Script/bullet.cs:16)：没有存活时间或最大飞行距离；未碰撞的子弹可一直更新。碰撞所属船列表也缺少空值保护。
- [SpawnTrigger.cs:38](D:/unityProject/star-main/Assets/Script/SpawnTrigger.cs:38)：不检查预制体数组为空、元素为空；主场景当前存在 enemyPrefabs=[空引用]、npcPrefabs=[] 的启用配置，触发时无法正常刷怪。
- 建议：缓存并验证目标；正确初始化子弹实例；加入发射频率、寿命和有效伤害约束；生成前验证完整配置。上述资源增长和日志刷屏是卡顿风险，本次没有采集性能数据来认定它们是此前卡顿的根因。

### 11. P2：商店 UI 的临时 ScriptableObject 没有释放

- 位置：[ShopDisplayUI.cs:68](D:/unityProject/star-main/Assets/Script/Shopscript/ShopDisplayUI.cs:68)、[ShopListUI.cs:71](D:/unityProject/star-main/Assets/Script/ShopListUI.cs:71)。
- 每次刷新都会 Instantiate 物品 ScriptableObject；只销毁 UI 格子，没有跟踪并 Destroy 这些副本。Slot 也没有对应的副本清理。
- 后果：重复刷新会增加运行时 Unity 对象，可能持续到卸载未使用资源；还有 UI 格子重建带来的分配峰值。订单历史也未裁剪，长期运行时列表和 UI 工作量会增长。
- 建议：展示使用“物品定义+数量”，或明确拥有并销毁临时副本；参考 CargoDisplayUI 的副本生命周期管理，复用 UI 格子。

### 12. P2：存档读入缺少损坏/缺字段兜底

- 位置：[ShipConfigManager.cs:87](D:/unityProject/star-main/Assets/Script/UI/ShipConfigManager.cs:87)、[PlayerSpaceshipData.cs:73](D:/unityProject/star-main/Assets/Script/Player/PlayerSpaceshipData.cs:73)。
- FromJson 没有异常降级；即使包装对象非空，configs/shipIDs 仍可能为空，后续 Find 或访问会失败。
- 建议：校验 JSON、包装对象、集合、条目及引用 ID；保留坏数据备份并提供默认配置；增加数据版本和迁移入口。

### 13. P2：旧场景配置工具会覆盖已有设置

- 位置：[ShipCargoSceneSetup.cs:28](D:/unityProject/star-main/Assets/Editor/ShipCargoSceneSetup.cs:28)、[ShipCargoSceneSetup.cs:31](D:/unityProject/star-main/Assets/Editor/ShipCargoSceneSetup.cs:31)。
- 重复执行 Configure Main Scene Cargo Trading 会将现有货舱重置为容量 600、4×3，而当前场景是容量 603、5×3。
- 商店查找使用 FindObjectOfType<ShopNPC>，并只在 NPC 本体 GetComponent<ShopTradeDepot>，没有沿现有 tradeDepot 引用复用；可能为已配置商人创建另一套仓库。工具还会移动商人，最后直接保存场景。
- 建议：默认只补缺失组件；覆盖已有参数应显式选择，复用商人已有 depot，验证依赖并支持 Undo。

### 14. P2：旧失败恢复仍保留强制归零坐标

- 位置：[Person.cs:124](D:/unityProject/star-main/Assets/Script/AI/Person.cs:124)，由旧 MyGoAction 等失败恢复分支调用。
- currentPeriod 与 OnNullTimer 差值超过阈值时，直接将小人 localPosition 设为父物体的 (0,0)。
- 当前代码检索只发现 currentPeriod 初始为 0，没有发现持续推进它的代码；因此当前默认情况下未证明该阈值会触发，本次未复现这条瞬移路径。
- 建议：删除以“父级原点”作为通用恢复点的策略，改为最近合法节点或任务失败；恢复时记录原因、原位置和目标位置。

### 15. P2：装备校验与耗时预算有遗漏

- [WeaponSlot.cs:25](D:/unityProject/star-main/Assets/Script/InventoryScript/WeaponSlot.cs:25)：类型匹配与尺寸匹配使用 OR。会允许“类型对但过大”或“尺寸够小但类型错”的武器。该 API 是否走到取决于调用路径；装配 UI 的另一处筛选使用了正确的组合条件。
- [PathRequestScheduler.cs:41](D:/unityProject/star-main/Assets/Script/AI/Navigation/PathRequestScheduler.cs:41)：每帧最多两次请求是数量限制，不是耗时上限；CanReach 还直接同步寻路，绕过队列。队列缺少长度上限/合并，紧急请求持续到来可能饿死普通请求。
- [StationGridBaker.cs:79](D:/unityProject/star-main/Assets/Script/AI/World/StationGridBaker.cs:79)：分帧烘焙设置 isBaking 后缺少 finally；协程中止或异常可能留下烘焙中的标志，后续等待无法结束。
- 建议：装备约束必须同时成立；寻路加入时间/扩展节点预算与请求合并；异步状态在取消、异常及禁用时统一复位。

## 已有的有效护栏

- 建交易前检查正数量、物品权限、库存、停靠、资金、有限价格和目标空间；先预留再生成或锁定实体。
- 正常购买备货失败会回滚资金和空间；订单状态避免正常完成后的重复结算。
- 货物支持禁止搬运、交易锁和携带状态检查；搬运中止会放下物资、恢复碰撞并释放预留，释放函数有防重复标志。
- 员工/玩家的格子交付入口检查区域和距离，现有通道采用连续行走。
- 搬运有进度超时和失败重试间隔；AI 每帧状态推进有次数限制；寻路有请求数量限制；站点网格分帧烘焙；库存使用缓存。
- Slot 对自己的按钮监听先移除再添加，降低重复绑定；CargoDisplayUI 明确跟踪并销毁展示副本。

这些保护能够覆盖不少正常使用错误，但不能替代订单异常终止和跨系统状态一致性检查。

## 建议修复与验证顺序

1. 移除运行时 UnityEditor 依赖，完成一次 Player Build。
2. 修复货损退货闭环、跨区自然派工和作息中断恢复。
3. 加入离港前通道/搬运检查，收紧统一库存入口，处理长路径截断及旧坐标归零恢复。
4. 修复战斗空引用、发射冷却/子弹寿命、主场景空刷怪配置，以及商店展示对象释放。
5. 补齐数值、存档、配置工具与异步取消的护栏。

重点运行验证应包括：自然派工而非只强制指派；两个员工同时拆堆；搬运途中切换作息；销毁一件订单货物后取消；通道有人时起飞；长绕行路径；无敌人时开炮逻辑；多次开关交易界面；损坏存档及完整 Player Build。已有正常交付验证不能替代这些异常场景验证。
