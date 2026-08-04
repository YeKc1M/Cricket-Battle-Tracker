# SimBattle 记录字段说明

游戏内按 **F11** 打开「促织模拟对战」调试页（ququ-data 前端插件，IMGUI 窗口）。双方出战蛐蛐均可随意指定：**背包真实蛐蛐**（含伤势/灵性加成/当前耐久）或**品种模板**（`Config.CricketParts` 全品种含促织王，满状态，不要求背包里有）。设定次数 N 后分批模拟，**每一场**产生一条 `SimBattle` 记录，产生当下即 HTTP 上报 ququ-server（与 UiMatch 相同的 fire-and-forget 通道，不写本地 jsonl）。

server 端：`SimBattle` 原样存入 `raw_records`，并自 2026-08-02 起与 `UiMatch` 一样**解析进 `ui_match_results`、计入 `/api/winrate`**（批量模拟与真实对战共用同一 `CricketCombatContext` 战斗引擎，品种对阵胜负数据等价；注意模板蛐蛐是满状态假想个体）。改动前上报的存量 `SimBattle` 记录不回填，只进 `raw_records`。

## 顶层结构

```json
{
  "Kind": "SimBattle",
  "Time": "2026-08-01 21:30:00",
  "BatchId": "3f6b2c1e-....",
  "BattleIndex": 3,
  "BattleCount": 100,
  "ResultText": "SelfWin",
  "Self":  { "Name": "...", "ColorId": 139, "PartId": 42, "Source": "Template", "Snapshot": {...} },
  "Enemy": { "Name": "...", "ColorId": 14, "PartId": 0, "Source": "Inventory", "Snapshot": {...} },
  "Final": { "Self": {"Hp": 84, "Sp": 100, "Durability": 12, "IsFail": false}, "Enemy": {...} }
}
```

| 字段 | 类型 | 含义 |
|---|---|---|
| `Kind` | string | 记录类型，固定为 `"SimBattle"` |
| `Time` | string | 记录写入时间，`yyyy-MM-dd HH:mm:ss`，本机时间 |
| `BatchId` | string | 一批模拟（一次「开始模拟」）的 GUID，同批所有场次相同 |
| `BattleIndex` | int | 本场在批内的序号，从 1 开始 |
| `BattleCount` | int | 本批总场数 N |
| `ResultText` | string | 本场胜负：`SelfWin` = 我方（窗口左侧槽位）胜，`EnemyWin` = 对方胜 |
| `Self` | object | 我方蛐蛐（模拟时置于战斗左边） |
| `Enemy` | object | 对方蛐蛐 |
| `Final` | object | 双方**战斗结束时**的关键状态（见下） |

`Self` / `Enemy` 结构相同：

| 字段 | 类型 | 含义 |
|---|---|---|
| `Name` | string | 蛐蛐显示名，带品级 `<color>` 颜色标签（与真实 UiMatch 记录一致，经 `SetGradeColor(品级)` 生成） |
| `ColorId` | int | 体色 id，`Config.CricketParts` 配置索引；促织王为王自身的 id（1~21），呆物为 0，真色为其自身 id；读取失败为 -1 |
| `PartId` | int | 部位 id；促织王/真色/呆物为 0；读取失败为 -1 |
| `Source` | string | 出战来源：`Inventory` = 背包真实蛐蛐，`Template` = 品种模板 |
| `Snapshot` | object | **本场开始时**的完整状态快照，字段形状与 UiMatch 的 `Initial`/`Final` 完全一致（见 `docs/UiMatch字段说明.md` 的「Initial / Final 状态快照」一节） |

注意快照中 `Grade` 恒为 0：游戏自身的 `CricketCore` 隐式转换不从配置写入品级，真实 UiMatch 记录同样如此（游戏固有行为，模拟照抄）。

## Final 结构

`Final.Self` / `Final.Enemy` 结构相同，是战斗结束后的轻量状态（完整属性变化可从 `Snapshot` 与 `Final` 对比得出基础资源消耗）：

| 字段 | 类型 | 含义 |
|---|---|---|
| `Hp` | int | 结束时耐力（≤0 战败） |
| `Sp` | int | 结束时斗性（≤0 战败） |
| `Durability` | int | 结束时耐久（≤0 战死） |
| `IsFail` | bool | 是否战败（三条资源任一耗尽） |

## 观看对战动画（按 UiMatch 上报）

窗口「观看对战动画」按钮用**游戏原版斗蛐蛐战斗界面**把当前选定的对阵按三局两胜完整演出（同一对阵各复制 3 只），与后台批量模拟是同一个战斗引擎，但用游戏自己的随机源、动画与界面。实现要点（`frontend/SimBattle.cs` 的 `SimViewSession`）：

- 双方蛐蛐各伪造 3 只 `ItemDisplayData`（`fakeId` 从 1,000,000,000 自增，后端不存在；后端对不存在 id 的写操作全部静默 no-op），敌方 NPC 取当前地图格第一个非太吾角色（`MapDomainMethod.AsyncCall.RequestMapBlockCharacterList` + `WorldMapModel.CurrentBlockData`），地图无人/未读档时提示且不打开界面。
- 等 `Board.AllowSelectCricket == true`（存档预设回写完）且太吾显示数据就绪（`FeedTaiwuDisplayData` 置位标记）后才注入伪造蛐蛐，反射调 `OnClickStartCombat` 开打。
- **坑（两条路都崩 GameData.exe，后端调用必须完全跳过）**：原版 `CricketCombatBlackBoard.RequestData` 会调后端 `GetCricketCombatTaiwuDisplayData` 预取——①传伪造 id：后端 enemy 循环 `AllCricketData.Add(enemyCricket.Id, GetCricketData(id))` 对不存在的 fakeId 查出 null 仍 Add，序列化响应时 `Dictionary<int,CricketData>` 含 null value 直接 NRE；②传空列表：**空 `List<ItemKey>` 经 RawDataPool 序列化往返在后端变成 null**（`SerializationHelper` 反序列化 List 时 count==0 走 `list?.Clear(); return` 分支），方法内 `foreach` 直接 NRE。规避：`SimViewTaiwuDisplayDataPatch` 在 `SimViewSession.Active` 时 prefix return false 跳过该后端调用，由 `FeedTaiwuDisplayData` 本地构造 `CricketCombatTaiwuDisplayData`（背包缓存的 `TaiwuAllowCrickets`/`AllCricketData` + 伪造蛐蛐按 fakeId 并入真实 CricketData）赋给 `Board._taiwuDisplayData`，再照原 `HandlerGetCricketData` 顺序刷新预设状态、发 `CricketDataReady` 事件。
- **通用坑：任何收 List 参数的 DomainMethod.AsyncCall 都不能传空表**（空表到后端变 null）。本 Mod 相关调用已排查：拉背包的 `GetCricketDataList` 有 keys.Count==0 守卫；演示的 `GetCricketCombatTaiwuDisplayData` 整体跳过。
- 注意 `CricketCombatDisplayData` ctor 对 `AllCricketData` 缺 key 容错（TryGetValue），但**不能塞 null value**（`value.SpiritAddProperties` 会 NRE）——模板来源的伪造蛐蛐不并入字典，背包来源的并入真实 `CricketData`（伤势/灵性，与真实战斗表现一致）。
- **演示按 UiMatch 正常上报**：演示与真实对战同引擎（`CricketCombatContext.Simulate`）、同 Unity 全局随机源、enableLog:true，每局（2~3 局）产出一条标准 `Kind="UiMatch"` 记录，与真实对战同构，同样入 server `ui_match_results` 参与胜率统计（录制补丁曾按 `SimViewSession.Active` 跳过，已移除；录制路径已审查全部为前端本地取数，伪造数据下安全）。
- `ViewCricketCombat.DoSettlement` 仍被补丁替换为自行关界面（伪造 id 走原版结算会让后端 `SettlementCricketWager` NRE 并转移赌注）——**拦截的只有后端结算，上报不受影响**。
- 三局两胜比分同时显示在窗口结果区；记录不产生 `WagerBattle` 结算记录（无押注）。

## 模拟语义与数据构造

- 每场都**重新构造**双方 `CricketCombatData` 和 `new CricketCombatContext(l, r, enableLog: false, simBridge)` 后 `Simulate()`（返回值为左胜=我方胜）；随机源是独立的 `System.Random` 桥（`SimRandomBridge`），不污染 Unity 全局随机流。
- 背包蛐蛐列表经两步异步拉取：`GetCharacterItemsDisplayData`（背包物品，滤 `RealKey.ItemType == 11`）+ `GetCricketDataList`（批量伤势/灵性，与请求 keys 按下标对应），与角色菜单同路径，未载入存档时安全返回并提示（战斗专用的 `GetCricketCombatTaiwuDisplayData` 后端在未载入存档时会 NRE 崩溃，不可用）；加载超过 10 秒视为后端无响应，解除"加载中"。
- 背包蛐蛐的构造照抄 `CricketCombatDisplayData` 的做法：`CricketCoreUtils.BuildCricketBaseProperty` + 灵性加成（`SpiritAddProperties`）+ `CricketPolymorphHelper.FindCricketSkill` 技能 + 当前伤势与耐久，Hp/Sp 回满。
- 模板蛐蛐满状态、无伤势/灵性；耐久按游戏生成公式的基础值 `品级+1 + 总耐力/20`（去掉了生成时的 65%~135% 随机因子，品级规则照抄 `Cricket.CalcGrade`：促织王按 0 算）。
- 「不战而胜」判定（双方呆物、品级差≥6 等）与真实战斗一致，由 `Simulate()` 内部的 `CheckWithoutFight` 执行；因此模板对模板也可能出现一方直接获胜。
- 模拟是分帧执行的（每帧最多 50 场），大批量（如 10000 场）需要若干秒，窗口显示进度，可随时取消；已完成的场次记录已上报，不回滚。

## 完整示例

```json
{
  "Kind": "SimBattle",
  "Time": "2026-08-01 21:30:00",
  "BatchId": "3f6b2c1e-9a4d-4e2f-8b1a-5c7d2e0f1a2b",
  "BattleIndex": 1,
  "BattleCount": 10,
  "ResultText": "SelfWin",
  "Self": {
    "Name": "正白玉鼎",
    "ColorId": 139,
    "PartId": 42,
    "Source": "Template",
    "Snapshot": {
      "Grade": 0, "Hp": "120/120", "Sp": "100/100", "Durability": "12/12",
      "Vigor": 55, "Strength": 40, "Bite": 48, "Deadliness": 5, "Damage": 10,
      "Cripple": 3, "Defense": 8, "DamageReduce": 4, "Counter": 6,
      "Skill": "AdvanceParry",
      "Injury": { "Hp": 0, "Sp": 0, "Vigor": 0, "Strength": 0, "Bite": 0 },
      "IsFail": false, "IsDie": false
    }
  },
  "Enemy": {
    "Name": "真三色",
    "ColorId": 14,
    "PartId": 0,
    "Source": "Template",
    "Snapshot": { "...": "..." }
  },
  "Final": {
    "Self": { "Hp": 84, "Sp": 100, "Durability": 12, "IsFail": false },
    "Enemy": { "Hp": 0, "Sp": 120, "Durability": 18, "IsFail": true }
  }
}
```
