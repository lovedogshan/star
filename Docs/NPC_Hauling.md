# NPC 搬运功能使用说明

## 快速体验

- 打开 `Assets/Scenes/HaulingDemo.unity`，进入 Play。3 名员工会将 115 个钢材（steel）和 45 个食物（food）分批搬入右侧蓝色存放区。
- `Tab` 打开指挥模式；`P` 打开员工管理。员工的「搬运 / 采集」优先级为 0 时，不领取自动搬运。
- 普通模式直接点击物资，左下角出现专属面板，可禁止/允许搬运、优先搬运或分配员工；无需进入命令模式。禁止时物资上出现红叉，允许时立即消失，不显示其他状态图标。
- 先点击员工，再点击物资即可向该员工发布优先搬运；也可在物资面板中打开「分配给员工」列表。
- 「Tab → 区域 → 物资存放区」后在地面拖拽划区。退出命令模式，点击区域空闲格子，左下角出现仓储设置，可选择优先级、总数量上限、启用及自动搬运开关，并逐项勾选允许物品，最后点击「应用设置」。点击货物优先选择货物，要选仓储区请点击空闲格子。
- 允许物品在打开仓储面板时读取已加载的物品定义、交易物品库、场景物资及已有过滤项；后续出现物资后可点「刷新物品列表」或重新选择仓储区。不会每秒全场景扫描。全部允许也接受以后新增的物品；全部禁止明确拒绝全部物品。过滤编辑在应用前不改变仓储行为。
- 点击空白处、关闭按钮或按 Esc 取消选择。物资面板和仓储面板互斥显示，命令界面只保留原有指令工具。
- 仓储被物资占满时，先点击任意其中物资，再点「选择所在存放区」即可切换到仓储设置。
- 容量 -1 表示不限物品总数；实际仍受可用格子和每堆堆叠上限约束。优先级 0~3，数值越大越优先。
- 已正确入库的物资只会迁移到更高优先级的区域，同级不反复搬动。

## 主场景

`Assets/rougetrade1_0demo.unity` 的 SpaceStation 下已加入三堆可搬运物资（共 115 steel、45 food）。进入 Play 后，按 Tab → 区域 → 物资存放区，在空间站可通行地板上划出区域，员工即可领取搬运。

添加更多货物：将 `Assets/Prefber/Cargo/CargoCrate.prefab` 拖进飞船或空间站导航区域下；也可选中区域内对象，再使用菜单 `Tools → Hauling → Create Cargo At Selection`，随后调整到地板上。

货物应归属正确的 `NavigationRegion`。父节点带有 NavigationRegion 时可自动解析；不在区域层级下的货物会尝试按所在位置查找区域。重叠的船站环境建议显式指定 Region。

## Inspector 配置

### CargoCrate2D（场景里的物资堆）

- Item Data：可选的 `item` 定义；有定义时使用定义的 itemID、名称、重量和堆叠上限。
- Cargo Id：没有 Item Data 时使用的物品 ID，例如 steel。
- Quantity：这堆物资数量；允许初始数量超过堆叠上限，员工会逐趟拆分。
- Category：仓储分类，默认 Cargo。
- Unit Mass / Stack Limit：未绑定 Item Data 时的单件重量、堆叠上限，默认 1 / 75。
- Forbidden：禁止搬运；运行时通过选中物资后的专属面板切换。CargoForbiddenIndicator 自动补齐，提供红叉标记。
- Region：所属导航区域。
- 推荐使用 Trigger Collider2D，让玩家可以点选货物且不会阻塞舱内寻路。搬起时会禁用货物碰撞及刚体模拟，放下时恢复原状态。

### PersonCarry（员工携带槽，运行时自动补齐）

- Max Mass：最大总重量，默认 25。
- Max Items：单趟数量上限，默认 25。
- Visual Offset：携带物显示偏移，员工本地坐标。
- Loaded Slowdown：负重减速比例，默认 20%。

需要自定义员工参数时，可提前手动挂载 PersonCarry，自动初始化会保留已有组件。

## 调度与数量规则

- 从源堆取走的数量 = min(源堆数量、员工负重可携带数量、目标格剩余堆叠容量、区域剩余容量)。
- 同一源堆在拾取前仅由一名员工预约；拾取拆分之后释放剩余物资，其他员工可以继续领取。目的地每格仅允许一趟任务预约，防止并发超量。
- 需求生成时不占用目的格；员工开始执行时才预约。手动排队的任务也不会提前占仓储格。
- 目的地优先级优先；同级优先补充已有兼容堆，再按距离选择。
- 领取时验证到货物和到仓储两段路径；运输时持续验证目标是否存在、启用、过滤匹配以及容量是否足够。
- 仓储失效时尝试更换目的地；失败时在员工脚下放下物资，5 秒冷却后重新生成需求。
- 玩家打断/取消、员工禁用/死亡会放下物资并释放预约。排班变化时，已搬起物资的员工先完成当前一趟；尚未拾取的普通任务取消。
- 仓储位置保存为区域和格子，世界坐标动态转换，支持飞船移动旋转；放下的货物挂到该区域坐标根节点。
- 地面库存、携带库存、落地堆之间执行数量转移。不会自动增加飞船 `Cargo.asset`，避免同一物资在实体与货舱账面中重复统计。

## 代码入口

- `Assets/Script/Station/CargoCrate2D.cs`：物资堆、拆分、禁止标记、手动工作接口。
- `Assets/Script/AI/PersonCarry.cs`：携带槽、负重、物理恢复、携带物显示。
- `Assets/Script/Zone/StockpileZoneSystem.cs`：搬运需求、仓储选择、目的地预约和四步搬运任务。
- `Assets/Script/AI/Commands/CommandOverlayController.cs`：指挥模式和世界命令入口。
- `Assets/Script/AI/Commands/SelectionManager.cs`：物资/仓储互斥选择，保留员工选择。
- `Assets/Script/AI/Commands/SelectionInspectorController.cs`：独立对象检查面板、仓储过滤草稿、员工分配。
- `Assets/Resources/UI/SelectionInspector.uxml` 和 `.uss`：对象面板布局与样式。
- `Assets/Script/Station/CargoForbiddenIndicator.cs`：只表示禁止搬运的红叉。
- `Assets/Script/Zone/HaulingDemoSetup.cs`：独立演示场景启动器。

## 验证

退出 Play 后执行 `Tools → Hauling → Run Integration Checks`。
检查使用隔离的 PreviewScene，不修改当前场景；结果写入 `Temp/Hauling/integration-results.txt`。
覆盖拆分与数量守恒、堆叠、负重、过滤、容量、多员工预约、取消落地、移动旋转区域、目的地删除，以及仓储优先级迁移。

搬运、选择互斥、红叉切换与全部禁止过滤共 43 项 Unity 集成检查通过。过滤源码另有 8 项独立检查通过，240 次随机路线查询与 BFS 可达性结果一致。主场景完成空闲 CPU 采样，卡顿排查及优化详见 `Docs/Performance_Stutter_Investigation.md`。

实际 Play 验证：独立场景自动搬完 115 steel + 45 food，共 160 件物资，剩余任务数为 0；主场景另行验证真实导航网格及员工工作。

## 当前范围

更新：飞船货舱和运输交易现已接入，支持停靠后经区域通道装卸，详见 `Docs/Ship_Cargo_Trading.md`。下方为普通仓储搬运最初版本的范围。

已实现同一 InteriorGrid 导航区域内的实体搬运。跨飞船/空间站、气闸与 EVA 运输，建造/生产供料以及与飞船货舱资产之间的装卸，需要单独接入。区域和地面货物尚未加入完整世界存档，重新进入 Play 会重置。第一版不在途中顺路收集多堆货，也不让多人同时预占同一源堆的不同数量。

