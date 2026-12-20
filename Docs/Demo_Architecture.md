# 初版 Demo 游戏架构方案

适用 [rougetrade1_0demo.unity](../Assets/rougetrade1_0demo.unity) · Unity 2022.3.55f1c1 · 对应[基础玩法与验收数字](Base_Trade_Demo_Plan.md)。本文是技术设计。下文标有“新增”的类型和接口尚未实现。

## 1. 决策和边界

**采用场景组装的模块化架构。** 沿用 GameObject、MonoBehaviour、普通 C# 任务对象和 ScriptableObject。先把仓库调拨、商店交易做成两个独立的业务模块，共用现有实体物流。模块由 Inspector 显式配置，在开局启用，重开时销毁。第一版不支持运行中拔掉尚有货物在途的模块。

| 范围 | 本版选择 |
|---|---|
| 玩家体验 | 一艘船、三名员工、一个玩家仓库 A、一个 NPC 商站 B。A 装钢材 → B 出售 → B 买食品 → A 卸入库。允许只卖后空返 |
| A 站 | 仅新开局发放自有钢材，仓储和双向搬运免费。无商人、报价、商店账户、交易终端或定时补货 |
| B 站 | 只在当前泊位确属 B 且通道可用时交易。商店和收发区独立于玩家资产 |
| 扩展范围 | 先支持编译期模块与场景开关。暂缓全局事件总线、通用服务定位器、动态 DLL、外部 MOD、正式存档和 ECS 迁移 |
| 验收边界 | 关闭贸易后，A 能独立完成取货、装船、撤销与卸回。打开贸易后，B 仍通过原有商业订单结算。燃料、战斗、委托、加工均不参与本次验收 |

### 运行关系

```mermaid
flowchart TD
    Boot[DemoBootstrap 场景组装] --> Dock[停靠与当前站]
    Boot --> Base[BaseTransferService 基地调拨]
    Boot --> Shop[TraderManager 商站交易]
    UI[玩家指令和面板] --> Base
    UI --> Shop
    Base --> A[BaseTransferOrder]
    Shop --> B[CargoTradeOrder]
    B --> Cash[资金冻结和商业结算]
    A --> Port[ICargoShipment 运输约定]
    B --> Port
    Port --> Trips[CargoTransportSystem 分趟搬运]
    Trips --> Jobs[TaskController 和 JobSystem]
    Jobs --> AI[AIBehavior 和 PersonNavigation]
    AI --> Hands[PersonCarry]
    Player[PlayerCargoCarrier 手搬] --> Hands
    Hands --> Store[实体货箱和库存格]
    A -.完成通知.-> Log[DemoRunProgress 航次记录]
    B -.完成通知.-> Log
    Dock -.停靠状态.-> Log
```

图中实线表示组装或调用，虚线表示通知。关键约束是物流层只了解要运什么、运到哪、哪个格子可用。资金、归属和完成规则由订单所属业务处理。玩家和员工不能各写一套交货逻辑。

## 2. 从现有代码出发

| 已核对的实现 | 初版改法 |
|---|---|
| [TraderManager.Awake](../Assets/Script/Shopscript/TraderManager.cs) 会在同一物体找不到 CargoTransportSystem 时自动添加 | 把运输组件放到独立常驻场景物体。先修改 [CargoTradingValidation](../Assets/Editor/CargoTradingValidation.cs) 的测试初始化和取组件逻辑，显式创建并传入运输实例，替换 `manager.GetComponent<CargoTransportSystem>()`。再移除商店的隐式创建。校验全场只有一套运输调度，避免禁用 B 连带关掉物流 |
| [SpaceStationController](../Assets/Script/Station/SpaceStationController.cs) 目前引用 DockingZone2D 和 StorageZone2D | 增加站点 ID、归属、区域与站门。A 显式绑定 CargoInventoryArea。保留旧 StorageZone2D 给原有用途，不充当新仓库的第二份账 |
| [CargoTransportSystem.DestinationFor](../Assets/Script/Station/CargoTransportSystem.cs) 识别交易货，普通货已入库就跳过 | 有运输单先取该单目标；无单且已入库则保持原地。散货仍按原过滤规则处理。不能删除已入库判断来实现装船 |
| [CargoCrate2D](../Assets/Script/Station/CargoCrate2D.cs)、[CargoInventoryArea](../Assets/Script/Station/CargoInventoryArea.cs)、[PersonCarry](../Assets/Script/AI/PersonCarry.cs) 的取货、合堆、拆堆、预留均直接传递 CargoTradeOrder | 只在物理运输路径抽取共享接口。B 的购买、出售、冻结、货损结算继续留在 [CargoTradeOrder](../Assets/Script/Shopscript/CargoTradeOrder.cs) |
| [TaskController](../Assets/Script/AI/TaskController.cs) 调用 [JobSystem](../Assets/Script/AI/Jobs/JobSystem.cs)，再由 AIBehavior 执行任务 | 保留排班、工作优先级、区域工作板、预约、人员导航和四步运输动作。调拨模块不直接操纵 NPC 的 Transform，也不另起派工循环 |
| [DockableShip2D.BeginTakeoff](../Assets/Script/Station/DockableShip2D.cs) 直接检查船员和 TraderManager | 保留飞船状态机。把离港理由集中在同一入口，仓库、商店以可选规则参与，按钮和实际起飞共用 |
| [ShopTradeDepot](../Assets/Script/Shopscript/ShopTradeDepot.cs) 保存运行时商品与商家资金 | 仅配置在 B。补齐 receivingArea，纠正收发区导航引用。补货表可空，关闭补货完成核账测试 |

## 3. 场景组装与模块生命周期

建议保留原有场景对象和脚本 GUID，不为目录整洁批量迁移组件。下图表示职责与引用，已有系统无需强制改变父级。

```text
DemoRoot
  DemoBootstrap             新增，持有显式引用和 DemoConfig
  DemoRunProgress           新增，只读统计与目标
SharedSystems
  TaskController / JobSystem / ScheduleSystem / ReservationManager
  CargoTransportSystem      独立于商店，唯一实例
  BaseTransferService       新增，持有当前船的调拨单
Ship
  DockableShip2D / ShipCargoDockLink / ShipCrewManifest
  ShipCargoHold / DepartureGate（新增）
Station A · region 301
  SpaceStationController / DockingZone2D / 站门 / BaseWarehouse
Station B · region 302
  SpaceStationController / DockingZone2D / 站门
  TradeRoot                 可关闭，含 TraderManager、商人、depot、交易面板引用
  Shop Output Area / Shop Receiving Area
```

**开局顺序**

1. 新增 `DemoConfig` 资产，建议保存钢材和食品定义、初始数量、B 报价和推荐运量。场景对象引用保存在 `DemoBootstrap`。已有 currency.startingMoney 和 B 商店模板分别保有资金、商店库存初值，不复制配置。运行时不改共享资产。
2. 在场景 Start 阶段校验引用、单例数量、站点和区域 ID。保留原组件 Awake 的局部初始化，避免依赖不同物体间的 Awake 顺序。检查 TaskController 已创建的运行服务，避免重复创建。玩法入口在 Ready 前禁用。
3. 绑定当前船与站点、安装离港检查、订阅事件。仅在全新一局时用 TryCreateAndStore 将 200 件钢材存入 A，验证 75 + 75 + 50。重连、重新启用面板、重新靠泊都不能重发。初始化局部失败时清理本次创建的对象后再重试，或完整重开本局。
4. 从 A 接近点正常停靠。验证船的 CurrentDockingZone 与泊位的 CurrentShip 双向一致，船内 101、站内 301 网格就绪且可通行后再开放操作。B 关闭时 A 仍可独立就绪，提示仅开放仓储测试。
5. 退出先停止新指令和派工，再停止在途任务，释放预约、退订事件、清理本局静态引用。重开通过重新载入正式场景验证。首版不在运行中卸载有活动订单的模块。

**插件边界**　一个功能只需在自己的场景根节点挂组件、绑定依赖、注册可选规则并在退出时解除。现有单例暂留在旧实现内部。新订单通过构造参数接收依赖，新面板用序列化引用，不新增全局 Instance 或每帧全场搜索。模块可开关指功能可停用，首版依然一起编译。

## 4. 最重要的改动：统一运输约定

### 4.1 一张业务单，多趟实际搬运

`BaseTransferOrder` 和 `CargoTradeOrder` 都代表整批需求。已有 `CargoTransportTask` 代表一名员工的一趟。一次 60 件、每趟最多 25 件时，可分 25 + 25 + 10。一个源堆同一时刻由一个人领取，不能假定三人同时从同一堆取货。手搬也消耗相同的待交付数量。

建议在 `Assets/Script/Station/Logistics/` 新增下列纯 C# 约定。示意签名对应现有运输方法，实施时优先保留既有公开调用。

```csharp
public interface ICargoShipment
{
    bool IsActive { get; }
    bool CanTransport(out string reason);
    CargoInventoryArea Destination { get; }
    CargoSpaceReservation DestinationSpace { get; }
    bool IsAtDestination(CargoCrate2D stack);
    void Track(CargoCrate2D stack);
    void Untrack(CargoCrate2D stack);
    void RequestReview();
    void ReportBlocked(string reason);
}

public interface IDepartureRule
{
    bool CanDepart(DockableShip2D ship, out string reason);
}
```

- 物流只依赖上面的运输接口。业务单自己保存 ID、源区、物品、批量、状态和所属船。任务派发与取货时调用 `CanTransport(out reason)`，由业务单检查船、泊位和通道，避免任务强转回商业订单读取 Hold。
- 货箱只保留一个可写的 `Shipment` 引用及现有 `OrderQuantity`。迁移期如有旧代码需要 TradeOrder，提供指向同一字段的兼容访问器，逐步移除。严禁两个可写的独立订单字段。没有单据才是普通散货。
- `CargoSpaceReservation.Order`、`ICargoInventory` 的预留与提取参数、任务的 Order、`CancelTrips` 和玩家手搬路径一起适配。ReserveReturn 当前读取商业单的 Item 和 Quantity，改为显式传入物品、数量和运输单。存入成功、拆堆和销毁只请求复核，实际复核由所属服务在当帧操作完成后执行一次。保留 B 现有 LateUpdate 复核，消除重复结算入口。
- 同步检查 [PlayerCargoCarrier](../Assets/Script/Station/PlayerCargoCarrier.cs)、[StorageZone2D](../Assets/Script/Station/StorageZone2D.cs)、[区域搬运](../Assets/Script/Zone/StockpileZoneSystem.cs) 及选中面板。被任意运输单占用的箱子都不能被普通库存提取、区域搬运或另一张订单抢走。UI 按具体业务显示「基地调拨中」或「交易锁定」。

### 4.2 A 站调拨的完整流程

| 时点 | 责任与规则 |
|---|---|
| 下指令 | 新增 BaseTransferService.TryStart。按钮只传物品、方向和数量。服务从当前船与 A 解析源区、目标区，校验停靠、通行、可用量、过滤和容量。首版同一艘船同时只允许一笔基地调拨 |
| 建单 | 先预留目标区，再逐堆锁定所需数量并保留源格。任一步失败，回滚本次所有锁和票据，不发布任务。首版允许保守地独占源堆，剩余未选数量在解锁后恢复可用 |
| 取货 | 通过 DestinationFor 发现已锁定的库存箱，复用现有四步任务。可提取量取人员能力、箱内数量和 OrderQuantity 的最小值。75 件选 60，取走 25 后源堆 50、待取 35，另 15 件不计入本单 |
| 在途 | PersonCarry.PickUp、PutDownAmount 和 CargoCrate2D.Take 传递同一单据及对应份额。Q 放下或任务中断后，箱子留在当前区域，仍归原单，人员预约可释放并重新派工 |
| 入库 | 玩家与 AI 均需走近合法格，再调用 TryDepositAtSlot。合堆时转移份额并移除空箱跟踪；进入触发区、拿起、放在地上都不计入库。保留船舱原有堆叠规则 |
| 完成 | 按已跟踪且确实位于目标库存的实物份额复核。全部到齐才解锁、释放预留并发送一次完成事件。调整库存由实物操作完成，禁止按订单数量再加一次 |
| 取消 | 停止新领取，取消本单旧行程。已到目标的部分留在目标并解锁，未取的留在源区，在途及掉落的份额改送源区。玩家手持时提示送回或放下。实际退完才释放源格并允许离港 |
| 异常 | 路线中断先暂停并保留票据。丢箱时报告缺口并停止成功判定，允许收回剩余实物和结束异常单，禁止凭空补货。商业单继续走原货损扣款路径 |

**两个容易遗漏的细节**

1. **预留的寿命不同。** 人员对目标的预约由每趟任务释放。整单的目标容量和退回空间由业务单统一释放。调拨取消只退在途部分，调整退回票据的 Total 和来源占用，不能把已经留在目标的 20 件继续算作应退。取消期间保留用于合回原堆的身份，退完再统一解锁源堆。商业退货继续按原规则退回全部实存订单货。
2. **不同单据不能误合堆。** 现有 CanStackWith 和 ReserveInternal 检查订单身份。初版为活动单保留独立目标格，普通旧堆不直接接收锁定货物。目标格不足时提前拒绝并显示原因。单据结束后允许在同一库存内合并兼容的未锁堆，防止反复小单占满格子。A 示例仓库建议至少 8 格，货舱保持 5×3、603 件、承重 1,000。

例子：初始 A 有 200，申请装 60，已交 20、在途 20、待取 20。此时 A 实物 160、船内 20、在途 20。取消并退完后 A 为 180、船内 20。继续原目标时只补 40。全程余额 5,000、冻结 0、商业订单数 0。

### 4.3 B 站交易的独有规则

保留 TraderManager 创建订单、CargoTradeOrder 结算、ShopTradeDepot 管理商家库存。只在 B 校验站点、报价与资金。售出从舱内锁货并冻结商家款项，买入冻结玩家资金并从商人库存备货。报价必须来自同一份 B 配置，沿用 Steel.asset 的定义但不要拿资产基础价 1 当作收购价 16。

商业结算完成后再发成交事件。任务、仓库、UI 和航次记录不得改写余额。B 交易退货必须维持原有完整退回与货损处理，不能复用 A 的“保留已交部分”语义。参考[退货与货损](Order_Loss_Recovery.md)。

## 5. 停靠、界面和通知

**当前站只认一个来源。** 只有 DockableShip2D.IsDocked 且 CurrentDockingZone 绑定了有效站点时才有当前站。船端 [ShipCargoDockLink](../Assets/Script/Station/ShipCargoDockLink.cs) 关闭旧连接，依据当前站解析站门。A 和 B 不能同时开放。离港时清空旧商店、选中商品和旧站交互，后台命令再次校验，不能仅靠隐藏按钮。

**离港规则。** 新增 DepartureGate，以显式列表依次检查现有船员转移、三人实际位置、过门动作、在途调拨和商业退货。A、B 各自提供 IDepartureRule，未启用的功能不注册。保留驾驶和靠泊的原生条件。HUD 和 BeginTakeoff 调用同一组检查。完成交付后重查，不靠 UI 自行清锁。无活动任务时商店配置缺失不能困住玩家。

| 使用位置 | 下发操作 | 读取与刷新 |
|---|---|---|
| A 仓库面板 | 装船、卸货、取消 | CargoInventoryArea.Changed、调拨进度、库存可用量 |
| B 商店及订单面板 | BuyItem、SellItem、Cancel | TraderManager.OrdersChanged、实际成交、资金可用量 |
| 船只与驾驶 HUD | 复用 [CrewAssignmentManager](../Assets/Script/AI/Crew/CrewAssignmentManager.cs) 召回、驾驶、停靠 | StateChanged、区域位置、DepartureGate 原因 |
| 航次小结 | 继续、重新开始 | 新增 DemoRunProgress 只订阅已提交的调拨、成交和停靠事件，不参与搬货或结算 |

采用直接方法返回成功或失败原因，跨模块通知用局部 C# event。新增完成通知携带航次、单据 ID、站点、方向、物品、实际数量和实际金额的只读快照。按业务类型与 ID 去重，取消的部分调拨记录实际保留量，退货或货损单独记录。库存 Changed 属于界面刷新信号，不能用它累计销量。面板打开时先读当前状态，关闭时退订。

## 6. 分步实施和放行标准

| 次序 | 本次改动 | 完成标准 |
|---|---|---|
| 0　保存基线 | 对正式场景留副本，先跑 CargoTradingValidation、HaulingValidation、ShopRestockValidation，记录已有失败和配置缺口 | 能区分原有问题和改动新增问题 |
| 1　独立启动 | 正式构建入口、区域 ID、开局靠 A、A 仓库初始化、物流脱离 TraderManager、交互层 | 禁用 TradeRoot 后新局仓库 200，手动搬 5 再搬回，重靠不增发。缺组件时提示对象路径 |
| 2　抽取运输接口 | 先让原商业单实现共享约定，逐一替换物流路径中的强类型，暂不新增 A 调拨 | 编译通过，B 订单的购买、出售、分批、取消、货损和手搬回归无新增失败 |
| 3　接入 A | 新增 BaseTransferOrder、BaseTransferService、仓库面板、离港规则 | 关贸易仍可自动装 60、退回、取消续搬。测 100 件跨堆、20 件小单重复、手搬接力、满仓与重开 |
| 4　接通 B | 当前站动态接驳、唯一商店、船员召回、B 报价与食品配置 | 只卖钢材后空返余额 5,960；另开局卖 60 钢材再买 60 食品回 A，余额 5,480 |
| 5　验收 Demo | 航次小结、异常反馈、独立包复跑 | 完整两轮后 A 钢材 80、食品 120，B 钢材 120、食品 80，玩家 5,960、商人 99,040，货舱空，无遗留任务和资金冻结 |

**自动检查建议**　新增 `Assets/Editor/BaseTransferValidation.cs`。保留原有 Tools → Hauling → Run Cargo Trading Checks、Run Integration Checks 和 Tools → Trading → Run Shop Restock Checks。为 B 的测试夹具显式绑定测试泊位与报价，不在正式代码中放宽校验。关补货测试钢材、食品各 200 件守恒，统计库存、手中、散落箱和商店未实体化库存时按同一实体只计一次。交易前后玩家与 B 商人现金合计 105,000，冻结款不重复加入总额。

**交付建议**　先交付步骤 0～3，单独证明 A 的仓储物流可以运行。再交付步骤 4～5。后续若接入新的运输来源，只需实现运输约定和本模块的业务规则。等实际引用已经单向，再按边界拆分程序集。以上验证均为实施后的验收要求，尚未执行。
