# AGENTS.md

## 项目概述

`ququ-data` 是游戏《太吾绘卷》（The Scroll of Taiwu）的一个本地开发数据 Mod。它的功能是记录每场斗蛐蛐（促织对战）的双方信息、初始/结束状态和胜负结果，实时 HTTP 上报到 ququ-server；仅当游戏内 Mod 设置的「Debug模式」开启时，才逐行追加写入游戏根目录下 `Mod/ququ-data/cricket_battles.jsonl`（一行一条 JSON，仅作 debug 用途）。

Mod 由两个独立的 C# 插件组成，分别针对游戏的后端和前端架构：

- **后端插件 `QuquDataBackend`**（`src/`，项目文件 `ququ-data.csproj`）
  - 目标框架 `net8.0`，根命名空间 `QuquData`。
  - 继承 `TaiwuRemakePlugin`，用 Harmony 在游戏后端程序集上打补丁。
  - 补丁点（`src/CricketBattleRecorder.cs`）：
    - `CricketBattleSimulator.SetBattlers` / `GetBattleResult`：事件脚本模拟战（促织大会、事件决斗等），产出 `Kind = "EventBattle"` 记录。注意 `GetBattleResult` 会把静态字段置空，所以必须在 **prefix** 里先取 `_cricketBattlerA/B` 引用，postfix 里再补全结果。
    - `ItemDomain.SettlementCricketWager`：玩家与 NPC 的赌注斗蛐蛐整场结算，产出 `Kind = "WagerBattle"` 记录。
  - 灵性成长自选后端（`src/SpiritGrowthChooser.cs`）：patch `Cricket.OfflineGrowthBySpirit`（private，字符串名）prefix——开关开且蛐蛐 `Owner` 是太吾背包时跳过原版加权随机成长（`__result=false; return false`），把一次成长记入待选队列（内存 List + 存档 Mod 数据 CSV 持久化：`DomainManager.Mod.SetString(context, ModIdStr, "CricketGrowthPending", true, csv)`，格式 `itemId,colorId,partId,名字;...`；`GrowthCount` 由 `AddSpirit` 在循环外统一 +=，不受影响）。玩家选择经官方 Mod 通道回传：`Initialize` 里 `DomainManager.Mod.AddModMethod(ModIdStr, "ChooseCricketGrowth", Action<DataContext, SerializableModData>)`（UnloadAllMods 先清表再加载插件，注册时机安全），回调带 DataContext，按 `PropertyIndex`（0~10 属性、11 耐久）应用成长——属性改 `GetSpiritAddProperties().PropertyAddValues` 后 `SetSpiritAddProperties(prop, context)`，耐久用 `GetMaxDurability()/GetCurrDurability()` 读、`SetMaxDurability/SetCurrDurability` 写（`MaxDurability` 字段是 protected）；成长值与原版一致（`GlobalConfig.CricketSpiritGrowthProperties=[10,10,1,1,1,5,1,5,5,1,5]`、耐久+1），原版成长通知（private `AddGrowthNotification`/`AddGrowthNotificationDurability`）反射调用、失败静默。`OnLoadedArchiveData` 读回队列，key 不存在时 `OfflineSetString` 补空串（否则前端轮询 `GetString` 在后端抛异常、回调永不返回）。原版只有太吾的蛐蛐会触发成长（`ItemDomain.SetCricketRecord` 仅太吾背包蛐蛐获胜才 `AddSpiritByWin`，另有 GM 命令）。后端引用新增了 `GameData.Combat.Cricket.dll`（`ECricketCombatPropertyType`）和 `GameData.Serializer.dll`（`SerializableModData` 的接口链）。
  - 日志路径由 `AppContext.BaseDirectory` 向上拼 `Mod/ququ-data/` 得到。

- **前端插件 `QuquDataFrontend`**（`frontend/`，项目文件 `frontend/ququ-data-frontend.csproj`）
  - 前端是 Unity/Mono 环境，目标框架 `netstandard2.1`，根命名空间 `QuquData.Frontend`。
  - 补丁点（`frontend/FrontendPlugin.cs`）：
    - `CricketCombatContext.Simulate`（prefix/postfix）：每场三局两胜中的**每一局**前后各取一次双方完整状态快照。
    - `CricketCombatBlackBoard.StartCombat`（postfix）：拿双方名字、种类 id（`GetCricketItem` 返回的 `ItemDisplayData.CricketColorId/CricketPartId`）和 Self/Enemy 归属（按 `RuntimeId` 核对左右归属），合并成一条 `Kind = "UiMatch"` 记录。
    - 「观看对战动画」演示会话的每一局同样经这三个补丁产出标准 `UiMatch` 记录上报（与真实对战同构，入 `ui_match_results` 参与胜率统计）；录制路径全部为前端本地取数，伪造数据下安全（曾按 `SimViewSession.Active` 跳过，已移除）。
  - 选将界面胜率显示（`frontend/WinrateDisplay.cs`）：斗蛐蛐点促织罐打开"促织选择"窗口时，在每只背包蛐蛐名字后追加它对当前罐子对应敌方蛐蛐（`CricketCombatKit.Board.EnemyCrickets[jarIndex]`，0=先锋/1=大将/2=主帅）的历史胜率，格式 `62%(8)`（胜率 + 总场次；无记录显示"无数据"），数据来自 ququ-server 的 `GET /api/winrate`（种类 id 对，异步查询带缓存，结果缓存 60 秒过期后重新查询，避免新数据不刷新；同时进行的 HTTP 请求并发上限 10，多出的排队）。补丁点：
    - `ViewCricketCombat.OnClickJar` / `HideSelectItemPanel`（均 private，postfix）：维护当前选择的罐子序号 `WinrateContext.CurrentJarIndex`；`OnClickJar` 时并发预取所有可选蛐蛐（`Board.TaiwuAllowCrickets`，与面板数据源一致）对当前敌方蛐蛐的胜率。
    - `CricketCombatSelectableCardItem.Set`（卡片/简略模式格子）与 `CricketCombatSelectItemCell.SetData`（列表/详细模式格子）postfix：给格子挂 `WinrateBadge` 组件，反射读 `RowItemMain.textName` 取原名，用 `RowItemMain.SetName(原名 + 胜率)` 追加显示。
  - 抓蛐蛐页面持有数量显示（`frontend/CatchCountDisplay.cs`）：抓蛐蛐页面（`ViewCatchCricket`，注意该类在全局命名空间）每个捕捉栏位底部显示「种类名×N」，N = 该种类**存活**蛐蛐的背包数 + 蛰室数（蛰室 = 太吾村中心建筑的陈列促织，代码里叫 CricketCollection）。数据由 `CatchCountQuerier` 两路异步并发拉取后按种类 id（ColorId + PartId）聚合：背包走与 SimBattle 相同的两步链（`GetCharacterItemsDisplayData` → `GetCricketDataList`，存活判 `!CricketData.NaturalDeath`）；蛰室走 `BuildingDomainMethod.AsyncCall.GetCricketCollectionDisplayData`（`CricketCollectionDisplayData.CollectionCrickets` 是陈列蛐蛐，`AliveCrickets: Dictionary<int,bool>` 是游戏官方的 itemId→是否存活，死蛐蛐不计数）。两路到齐后合并、`DataVersion++`，栏位上的 `CatchPlaceCountBadge`（新建子对象 TextMeshProUGUI，字体借自 `ViewCatchCricket.cricketNameText`，自建 TMP 没有中文字体会显示方块）检测到版本变化即刷新文本。回调不返回有 10 秒超时复位（在 Refresh 入口检查）。补丁点（均私有方法、字符串名）：`ViewCatchCricket.InitCatchPlace` postfix（反射读 `_catchPlaceList`（私有嵌套类型 `CricketPlaceInfo[]`，含 `CricketColorId`/`CricketPartsId`/`PlaceView`）给每个栏位挂 badge）、`OnEnable` / `FinishCatch` postfix（刷新计数）。种类名用游戏官方组名 `CricketCombineHelper.CalcCricketName((colorId, partId))` 元组重载（注意三参重载的 nameId 是物品模板 id，传 0 会恒返回模板 0 的名字，不能用）；标签锚定在草丛矩形右上角内侧（右对齐，品级标签在草丛上方、品种全名在中央，此位置不被其他 UI 遮挡）并加黑色描边，种类 id 每次重算时从 CricketPlaceInfo 引用现读（中途换种类也能跟上）。显示受游戏内 Mod 设置「抓蛐蛐数量显示」开关控制（`CatchCountQuerier.Enabled`，默认开）：关闭时 badge 隐藏标签且 `Refresh` 不发起任何数据请求，关→开时 badge 自动恢复显示并强制重算、拉一次最新数据。
  - 蛰室受伤蛐蛐高亮（`frontend/CricketCollectionInjuryHighlight.cs`）：蛰室（`Game.Views.Building.ViewCricketCollection`，注意全局命名空间的 `UI_CricketCollection` 是旧版遗留不要碰）右侧选择物品列表里，受伤蛐蛐的名称文字染红。受伤 = 耐久未满（`ITradeableContent.Durability < MaxDurability`）或属性带伤（`CricketData.Injuries` 任一项 > 0，正数=受伤）；格子数据 `CricketCollectionFirstCellData.ItemData`（`ITradeableContent` 接口）上直接带这些字段，无需异步请求。补丁点：`CricketCollectionFirstCell.SetData` postfix——反射私有字段 `label` 取名称 TMP（取不到则 `GetComponentInChildren` 兜底），Get-or-add `InjuryTintCache` 组件缓存名称原色与最近数据，染色/恢复原色两分支都写防滚动复用残留（罐子 tab 复用同一格子类，先判 `ItemType == 11`；`CricketData`/`Injuries` 可能为 null）。显示受游戏内 Mod 设置「蛰室受伤高亮」开关控制（默认开），切换时 `ReapplyAll()`（`FindObjectsOfType` 遍历已缓存格子）立即重算当前界面，无需等列表刷新。注意 `ListStyleGeneralScroll` 的 `CellStyleProvider`/`specialBg` 在现版本没接线，不要依赖。
  - 村庄元鸡领养信息显示（`frontend/ChickenAdoptionDisplay.cs`）：大地图悬停村庄地块时，在地块 tooltip（`MouseTipMapBlock`，注意有**两个同名类**：全局命名空间旧版 + `Game.Views.MouseTips` 新版，都 patch 同一个 postfix，只有一个会实际执行）的聚居点信息栏（`_settlementLayout`，私有字段按运行时类型反射读取）下追加一行：村里还有元鸡 → 绿色「元鸡：名字（膂力+2 悟性+3 …）」；已被领养走 → 灰色「元鸡：已被领养」。取数走桥接两跳链：`BuildingDomainMethod.AsyncCall.GetSettlementChickenList(settlementId, ignoreFulong: true)` → `List<int>`（空 = 已被领养），非空再 `GetChickenData(ids[0])` → `Chicken`（含 TemplateId）；名字/加成在前端本地查 `Config.Chicken.Instance[templateId]`（Name/FeatureId）→ `Config.CharacterFeature.Instance[FeatureId]`（赐啼特性，非零六维/七情字段即加成，中文名硬编码）。补丁点是私有方法 `RefreshSettlementInfo`（字符串名）；悬停快速移动时用请求序号 + settlementId 双重比对丢弃过期回调，后端断开时回调不返回也无妨（下次悬停序号自增自动作废旧请求）。自建 TMP 字体借 `_cultureLabel.font`（同 CatchPlaceCountBadge 的理由），填字后 `LayoutRebuilder.ForceRebuildLayoutImmediate`。受游戏内 Mod 设置「元鸡领养信息」开关控制（`ChickenAdoptionTip.Enabled`，默认开）：关闭时隐藏标签、不发起请求。
  - 灵性成长自选窗口（`frontend/SpiritGrowthChooser.cs`）：后端推迟的灵性成长由本窗口呈现——每 2 秒 `ModDomainMethod.AsyncCall.GetString(null, ModIdStr, "CricketGrowthPending", true, cb)` 轮询待选队列（10 秒超时复位，同 CatchCountQuerier 模式），队列非空时弹 IMGUI 窗口：第一行显示蛐蛐名（后端 CSV 带解析好的名字，缺省回落 `CricketCombineHelper.CalcCricketName`）与剩余次数，12 个按钮（耐力+10/斗性+10/气势+1/角力+1/牙钳+1/致命+5/伤害+1/致残+5/防御+5/减伤+1/反击+5/耐久+1，成长值与 GlobalConfig 一致）。点击后 `ModDomainMethod.Call.CallModMethodWithParam(ModIdStr, "ChooseCricketGrowth", SerializableModData{ItemId, PropertyIndex})`（fire-and-forget），本地先移除并立即重轮询（后端回写为准）。「稍后」按队列长度 snooze，长度变化再弹。窗口宿主 `ViewMainMenu.OnInit` postfix 一次性创建（`QuquSpiritGrowthChooser` GameObject），GUI.matrix 缩放与透明点击阻挡面板均照抄 SimBattle 模式。**轮询门槛用 `BasicGameData.OnWorldDataReady`/`OnLeaveWorld` 两个 postfix 维护的 `InWorld` 静态标志，不能用 `TaiwuCharId >= 0`**（int 默认值 0，主菜单时 TaiwuCharId=0 会误判为已载入；2026-08-09 实测主菜单轮询 GetString 会让后端 `ModDomain.GetModData` 抛 `KeyNotFoundException`（存档 Mod 数据表只在进入世界后填充），直接把前后端桥接弄断开）。开关「灵性成长自选」关闭时前端不轮询不弹窗、后端恢复原版随机（`SpiritGrowthChooserWindow.Enabled`，默认开）。
  - 模拟对战调试页（`frontend/SimBattle.cs`）：游戏内按 **F11** 开关 IMGUI 窗口，双方出战蛐蛐均可指定为背包真实蛐蛐或品种模板（遍历 `Config.CricketParts.Instance`，呆物/真色/促织王/体色×部位，满状态），设次数 N 后分帧批量模拟（窗口 `Update()` 每帧最多 50 场），每场重新构造双方 `CricketCombatData` 和 `new CricketCombatContext(l, r, false, SimRandomBridge)` 跑 `Simulate()`，产出一条 `Kind = "SimBattle"` 记录经 `Uploader.Upload` 上报（字段见 `docs/SimBattle字段说明.md`）。背包蛐蛐取数走角色菜单同款两步异步：`CharacterDomainMethod.AsyncCall.GetCharacterItemsDisplayData`（背包物品，滤 `RealKey.ItemType == 11`）→ `ItemDomainMethod.AsyncCall.GetCricketDataList`（批量伤势/灵性，与请求 keys 按下标对应）；**不能调** `TaiwuDomainMethod.AsyncCall.GetCricketCombatTaiwuDisplayData`——其后端实现直接访问 `_taiwuChar.GetInventory()`，未载入存档时 `_taiwuChar` 为 null 会把 GameData.exe 崩掉（该路径只在斗蛐蛐界面内由 `CricketCombatBlackBoard.RequestData` 调用）。背包加载有 10 秒超时（后端断开时回调永不返回），未载入存档时显示提示。构造战斗数据照抄 `CricketCombatDisplayData` ctor 的做法（不能直接 new 它，内部依赖战斗中的 `CricketCombatKit.Board` 会 NRE）；模板耐久按游戏生成公式基础值 `品级+1+总耐力/20`。窗口宿主由 `ViewMainMenu.OnInit` postfix 一次性创建（`new GameObject("QuquSimBattle")` + `DontDestroyOnLoad`）。窗口按屏幕高度自适应放大（`GUI.matrix` 缩放，720p 为基准 1 倍，上限 2 倍）；窗口矩形区域下方垫一个 sortOrder 最高的全透明 uGUI 面板（Canvas + GraphicRaycaster + alpha 0 的 Image，仅窗口可见时激活）阻挡射线，防止点击穿透到窗口下面的游戏 UI——窗口外与「观看对战动画」的原版界面操作不受影响，故不做全屏模态阻挡。
  - 「观看对战动画」（同文件 `SimViewSession` + `SimViewDoSettlementPatch`/`SimViewTaiwuDisplayDataPatch`）：用原版斗蛐蛐界面把窗口选定的对阵按三局两胜演出——双方各伪造 3 只 `ItemDisplayData`（fakeId 从 1e9 自增，后端不存在，写操作全部 no-op）；**`GetCricketCombatTaiwuDisplayData` 后端调用必须整体跳过**（传 fakeId → 后端 `Add(id, null)` 序列化 NRE；传空表 → 空 List 经 RawDataPool 往返在后端变 null、方法内 foreach NRE，两条路都崩 GameData.exe），故补丁 prefix return false，由 `FeedTaiwuDisplayData` 用背包缓存本地构造 `CricketCombatTaiwuDisplayData` 喂给 `Board._taiwuDisplayData`（前置条件：背包缓存已加载，Start 里有校验）并照原 `HandlerGetCricketData` 顺序刷新预设、发 `CricketDataReady` 事件；敌方 NPC 取当前地图格第一个非太吾角色（`MapDomainMethod.AsyncCall.RequestMapBlockCharacterList`），等 `Board.AllowSelectCricket==true`（存档预设回写完）且数据就绪标记置位后再注入（背包来源蛐蛐的真实 `CricketData` 伤势/灵性已随喂入并入）并反射调 `OnClickStartCombat`；`Active` 期间 UiMatch 录制补丁照常上报（演示每局与真实对战同构，入 `ui_match_results`）、`DoSettlement` 补丁跳过原版结算（伪造 id 会让后端 NRE/转移赌注）改为 `HideUI` 收尾，比分从 `Board.MatchWinCount` 读回窗口显示。
  - 因为 `netstandard2.1` 没有 `System.Text.Json`，前端用手写的 `StringBuilder` JSON 序列化（`AppendSnapshot`/`AppendJsonString`），字段 `"Hp":"137/220"` 这类 `"当前/上限"` 是字符串字面量；胜率响应里的 `winRate` 也是手写解析。
  - 日志路径从前端程序集目录向上最多 5 级查找 `Mod/ququ-data` 目录。

`Config.lua` 是游戏 Mod 系统的配置文件，声明了前后端插件 dll 名、版本、描述等元数据，以及 `DefaultSettings` 设置项（五项：`DebugMode` Toggle（默认关）、`ShowCatchCount` Toggle（默认开，抓蛐蛐页面数量显示）、`HighlightInjuredCricket` Toggle（默认开，蛰室受伤蛐蛐高亮）、`ShowChickenAdoptInfo` Toggle（默认开，大地图悬停村庄显示元鸡领养信息）、`SpiritGrowthChoice` Toggle（默认开，灵性成长自选弹窗））。游戏内 Mod 管理界面会按 `DefaultSettings` 自动生成设置 UI，前后端插件分别在 `OnModSettingUpdate()` 钩子里用 `DomainManager.Mod.GetSetting`（后端）/ `ModManager.GetSetting`（前端）读取，即时生效（`NeedRestartWhenSettingChanged = false`）。

## 数据上报与 ququ-server

每条记录在**产生的当下**都会直接 HTTP 上报到本机的 `ququ-server`（`server/`，Go + Gin + SQLite）；本地 jsonl 仅作 debug 用途，只在游戏内 Mod 设置「Debug模式」开启时写入（默认关）：

- 后端插件由 `src/BattleUploader.cs` 上报（EventBattle/WagerBattle），前端插件由 `frontend/Uploader.cs` 上报（UiMatch/SimBattle），均为 fire-and-forget：**服务器不可达即丢弃该条，不重试、不补传、无偏移量持久化**。
- 服务器地址默认 `http://127.0.0.1:8080`，可用游戏根目录 `Mod/ququ-data/server_url.txt` 的第一行覆盖。
- 服务器接口：`POST /api/records`（接收记录）、`GET /api/winrate?selfColor=<体色id>&selfPart=<部位id>&enemyColor=<体色id>&enemyPart=<部位id>`（按蛐蛐种类 id 对的历史胜率 = 胜场/总场数，两个方向的对局都计入）、`GET /api/stats`。详见 `server/README.md`。

## 目录结构

```
ququ-data.csproj          后端插件项目（net8.0）
src/
  Plugin.cs               后端插件入口（TaiwuRemakePlugin，Harmony PatchAll）
  CricketBattleRecorder.cs 后端补丁与 jsonl 写入逻辑
  BattleUploader.cs       后端记录实时上报 ququ-server（fire-and-forget）
  SpiritGrowthChooser.cs  灵性成长自选后端：Cricket.OfflineGrowthBySpirit 拦截补丁 + 待选队列持久化 + AddModMethod 选择回调
frontend/
  ququ-data-frontend.csproj 前端插件项目（netstandard2.1）
  FrontendPlugin.cs       前端插件入口 + UiMatch 记录逻辑
  Uploader.cs             前端 UiMatch 实时上报 ququ-server（手写 JSON 请求体）；ServerUrl 属性供胜率查询复用
  WinrateDisplay.cs       选将界面胜率显示（WinrateQuerier 查询缓存 / WinrateContext 罐子上下文 / WinrateBadge 格子组件 + 4 个补丁类）
  CatchCountDisplay.cs    抓蛐蛐页面持有数量显示（CatchCountQuerier 背包+蛰室存活计数 / CatchPlaceCountBadge 栏位标签 + 3 个补丁类）
  CricketCollectionInjuryHighlight.cs 蛰室受伤蛐蛐高亮（InjuryTintCache 原色/数据缓存组件 + CricketCollectionFirstCell.SetData 补丁）
  ChickenAdoptionDisplay.cs 大地图村庄悬停显示元鸡领养信息（ChickenAdoptionTip 两跳桥接查询/请求序号防过期 + 两个同名 MouseTipMapBlock 类的 RefreshSettlementInfo 补丁）
  SpiritGrowthChooser.cs  灵性成长自选窗口（SpiritGrowthChooserWindow 轮询待选队列 + IMGUI 12 选项弹窗 + CallModMethodWithParam 回传选择 + ViewMainMenu.OnInit 宿主补丁）
  SimBattle.cs            模拟对战调试页（SimRandomBridge 独立随机桥 / SimCricketSelector 槽位选择 / SimSpeciesList 品种清单 / SimBattleRunner 批量模拟与上报 / SimViewSession 原版界面三局两胜演示 / SimBattleWindow IMGUI 窗口 F11 开关 + ViewMainMenu.OnInit 宿主补丁与 DoSettlement 结算补丁）
  DebugLog.cs             前端调试日志，追加写 Mod/ququ-data/frontend_debug.log（排查用，任何失败静默）
server/
  main.go / store.go / handlers.go  ququ-server（Go + Gin + SQLite，详见 server/README.md）
  go.mod
Config.lua                游戏 Mod 配置（Title/Version/插件 dll 声明）
deploy.sh                 编译并部署到 ../Mod/ququ-data/
docs/
  UiMatch字段说明.md       UiMatch 记录每个字段的详细说明（改字段时必须同步更新）
  SimBattle字段说明.md     SimBattle（模拟对战）记录每个字段的详细说明（改字段时必须同步更新）
  促织战斗机制.md          斗蛐蛐战斗机制（反编译确认）：属性作用、暴击/招架/反击/致残公式、回合流程
  cricket_battles.jsonl   真实输出的示例数据
```

## 构建与部署

两个项目**引用游戏本体的程序集**（`Private=false`，仅编译期引用、不复制到输出）：

- 后端引用 `..\Backend\*.dll`（即仓库上一级目录的 `Backend/`，含 `TaiwuModdingLib`、`0Harmony`、`GameData` 等）。
- 前端引用 `..\..\The Scroll of Taiwu_Data\Managed\*.dll`（游戏安装目录的 Unity Managed 程序集，含 `Assembly-CSharp`、`GameData.Combat.Cricket` 等）。

因此**只有在游戏安装目录下的 `ququ-data/` 子目录里才能编译**（HintPath 全部是相对路径）。克隆到别处会缺引用而编译失败。

```bash
# 分别编译（在仓库根目录）
dotnet build -c Release                                   # 后端 -> bin/Release/net8.0/QuquDataBackend.dll
dotnet build -c Release frontend/ququ-data-frontend.csproj # 前端 -> frontend/bin/Release/netstandard2.1/QuquDataFrontend.dll

# 一键编译并部署到 ../Mod/ququ-data/（部署前必须先关闭游戏，否则 dll 被占用）
./deploy.sh

# 编译并启动数据服务器（可选，Mod 没有它也能正常运行，只是记录不上报）
cd server && go build -o ququ-server.exe . && ./ququ-server.exe
# 国内网络拉依赖可用：GOPROXY=https://goproxy.cn,direct go build -o ququ-server.exe .
```

`deploy.sh` 会复制 `Config.lua` 和两个 dll 到 `../Mod/ququ-data/`，游戏下次启动即加载。

## 测试

项目**没有自动化测试**。验证方式是：

1. `./deploy.sh` 部署后启动游戏，实际打几场斗蛐蛐。
2. 在游戏内 Mod 管理界面打开 ququ-data 的「Debug模式」开关后，检查 `../Mod/ququ-data/cricket_battles.jsonl` 是否按预期追加记录（`docs/cricket_battles.jsonl` 有真实示例可对照；开关关闭时 jsonl 不增长属正常）。
3. 游戏日志里搜 `[ququ-data]` 前缀的 `AdaptableLog` 输出（后端）确认初始化与记录成功。
4. 若启动了 ququ-server：调 `GET /api/stats` 确认记录同步到库；`server/ququ-server.exe -import docs/cricket_battles.jsonl` 可导入存量数据。

## 代码风格与约定

- 注释、日志、文档均使用**中文**，请保持一致。
- 两个项目都是 `Nullable = disable`、`LangVersion = latest`，不使用可空引用注解。
- 补丁类用 `[HarmonyPatch(typeof(X), nameof(X.Method))]` 声明，命名形如 `XxxPatch`，内部 `Prefix`/`Postfix` 为 `private static`。
- **所有补丁和 I/O 都必须用 try/catch 包裹**：记录失败绝不能让游戏崩溃或影响玩法（后端用 `AdaptableLog.Warning` 记日志，前端直接静默吞异常）。`finally` 里要清掉暂存的快照字段。
- 前端环境受限（netstandard2.1、无 System.Text.Json），新增序列化代码时沿用现有的手写 `StringBuilder` 方式，不要引入新的依赖或 NuGet 包。
- 版本号有三处需要同步：`Config.lua` 的 `Version`、`Plugin.cs` 和 `FrontendPlugin.cs` 的 `[PluginConfig]` 第三个参数。

## 输出数据格式

`cricket_battles.jsonl` 中目前有三种记录（`Kind` 字段区分）。蛐蛐种类的稳定标识是 **`ColorId`（体色）+ `PartId`（部位）**，均为游戏 `Config.CricketParts` 配置索引（普通体色 109~144，部位 1~108；促织王占 `ColorId` 槽位 = 王自身 id 1~21、`PartId` 为 0，呆物 = (0,0)，读取失败才为 -1）；蛐蛐可以改名，所以 `Name` 只是显示名，不能用来标识种类。

- `UiMatch`：带战斗界面的对战，**每一局**一条，含双方蛐蛐名字、ColorId/PartId、Initial/Final 完整快照（品级、耐力/斗性/耐久、气势/角力/牙钳等攻防属性、技能、伤势、战败/战死标记）。字段详见 `docs/UiMatch字段说明.md`——**修改记录字段时必须同步更新该文档**。
- `SimBattle`：模拟对战调试页（游戏内 F8）跑出的模拟战，**每一场**一条，含 BatchId/BattleIndex/BattleCount、双方名字、ColorId/PartId、Source（Inventory/Template）、入场快照（与 UiMatch 快照同形状）和 Final 结束状态。与真实对战共用同一战斗引擎，server 同样解析进 `ui_match_results` 计入胜率（2026-08-02 前的存量记录不回填）。字段详见 `docs/SimBattle字段说明.md`——**修改记录字段时必须同步更新该文档**。
- `EventBattle`：事件脚本模拟战（无界面），含双方初始快照（名字、ColorId/PartId、属性等）、结束时的 Hp/Sp/耐久和 `Result`（0=左胜，1=右胜，其他=不战）。
- `WagerBattle`：赌注斗蛐蛐整场结算，含胜负、对手 NPC 姓名/Id、太吾方每只蛐蛐的名字、ColorId/PartId 和赛后耐久。

## 注意事项（安全与稳定性）

- 不要删除或截断 `cricket_battles.jsonl`——它是用户积累的战斗数据，代码只做追加写。
- `server/ququ.db`、`server/ququ-server.exe`、`server/server.log` 是服务器运行时产物，不要提交；已被 `.gitignore` 忽略。
- Harmony 补丁直接作用于游戏运行中的程序集，签名错误（改名/换参数）会在运行时静默失配或抛异常；修改补丁点后用游戏实测验证。
- `Config.lua` 的 `FileId` 必须保持非零固定值（当前为 1）：本地 mod（`Source = 0`）若 `FileId = 0`，游戏每次扫描都重新分配临时 ModId（一次启动内两次扫描会在 1/2 间漂移），导致 `SaveGames/ModSettings.Lua` 里持久化的 `0_N` 与运行时注册的 id 不一致，在 Mod 管理界面保存设置时游戏自身抛 `KeyNotFoundException`（反编译 `ModManager.ReadModInfo`/`CreateTempModId` 证实）。改动 FileId 后需同步检查 `SaveGames/ModSettings.Lua` 的 `ModNameToTempFileIdCache` 与 `ModOrder` 是否一致。
- 前端引用 `Assembly-CSharp.dll` 等游戏私有程序集，不要把它们复制进仓库或输出目录。
- `bin/`、`obj/` 已被 `.gitignore` 忽略。
