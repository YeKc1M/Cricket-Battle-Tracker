# UiMatch 记录字段说明

每场押注斗蛐蛐（以及促织大会等使用战斗界面的对战）按三局两胜进行，**每一局**产生一条 `UiMatch` 记录，追加写入 `Mod/ququ-data/cricket_battles.jsonl`，一行一条 JSON。

模拟对战窗口的「观看对战动画」演示（`SimViewSession`）走同一个原版战斗界面与 `Simulate()` 引擎，其每一局（三局两胜 2~3 局）也产出**结构与字段完全相同**的 `UiMatch` 记录，同样经 Uploader 上报、解析入 server `ui_match_results` 参与胜率统计——演示结果即该品种对阵的真实战斗数据，不与真实对战区分（双方各复制 3 份、对手 NPC 随机、无押注，故不产生 `WagerBattle` 结算记录）。

## 顶层结构

```json
{
  "Kind": "UiMatch",
  "Time": "2026-07-30 21:07:03",
  "Match": 1,
  "ResultText": "SelfWin",
  "Self":  { "Name": "...", "ColorId": 139, "PartId": 42, "Initial": {...}, "Final": {...} },
  "Enemy": { "Name": "...", "ColorId": 14, "PartId": 0, "Initial": {...}, "Final": {...} }
}
```

| 字段 | 类型 | 含义 |
|---|---|---|
| `Kind` | string | 记录类型，固定为 `"UiMatch"`（同一文件里还有 `WagerBattle` 整场结算、`EventBattle` 事件模拟战两种） |
| `Time` | string | 记录写入时间，`yyyy-MM-dd HH:mm:ss`，本机时间 |
| `Match` | int | 第几局，从 1 开始（一场最多 3 局） |
| `ResultText` | string | 本局胜负：`SelfWin` = 太吾方胜，`EnemyWin` = 对方胜，`Unknown` = 未能判定 |
| `Self` | object | 太吾（玩家）的蛐蛐 |
| `Enemy` | object | 对手 NPC 的蛐蛐 |

`Self` / `Enemy` 结构相同：

| 字段 | 类型 | 含义 |
|---|---|---|
| `Name` | string | 蛐蛐显示名（带 `<color>` 品级颜色标签，如 `"<color=#885390FF>正白玉鼎</color>"`；玩家改名后是自定义名，**不能用来标识种类**） |
| `ColorId` | int | 体色 id，`Config.CricketParts` 配置索引（普通体色 109~144，如正白=139）；促织王为王自身的 id（1~21，如两头枪=2、铁弹子=10），呆物为 0；读取失败为 -1 |
| `PartId` | int | 部位 id，`Config.CricketParts` 配置索引（0~108，如玉鼎=42）；促织王/真色/呆物没有部位为 0；读取失败为 -1 |
| `Initial` | object | **本局开始时**的状态快照 |
| `Final` | object | **本局结束时**的状态快照 |

`ColorId` + `PartId` 是蛐蛐种类的稳定标识（改名不影响）：组合蛐蛐显示名 = 体色名 + 部位名（如"正白玉鼎" = 正白139 + 玉鼎42），促织王/真色/呆物单独成名、只占 `ColorId` 槽位（`PartId` 为 0，如"两头枪" = 2、"真三色" = 14）。id → 名称映射见游戏目录 `The Scroll of Taiwu_Data/StreamingAssets/ConfigRefNameMapping/CricketParts.ref.txt`（名字与 id 两行一对）。

## Initial / Final 状态快照

两个快照结构相同。注意：战斗中被技能临时改变的属性会反映在 `Final` 里，`Initial` 是入局时的基础值。

| 字段 | 类型 | 游戏内名称 | 含义 |
|---|---|---|---|
| `Grade` | int | 品级 | 促织品级。**界面战快照中恒为 0**：游戏 `CricketPartsItem → CricketCore` 隐式转换不写入品级（品级数值口径为 0~8 越大越好，但那只影响事件战的品级差判定，见 `docs/促织战斗机制.md`） |
| `Hp` | string | 耐力 | `"当前/上限"`。三条战败资源之一；被**角力和牙钳**攻击削减。归零则战败 |
| `Sp` | string | 斗性 | `"当前/上限"`。三条战败资源之一；被"鸣叫"（气势攻击）削减，暴击/反击的攻击也附带斗性伤害。归零则战败 |
| `Durability` | string | 耐久 | `"当前/上限"`。三条战败资源之一；**只被未招架的暴击（每次 −1）和部分技能削减**。归零则促织死亡 |
| `Vigor` | int | 气势 | 每回合开始气势高方"鸣叫"削对方斗性（量=自身气势）；暴击/反击攻击附带等于气势的斗性伤害；并决定先手概率（高方 80% 先手） |
| `Strength` | int | 角力 | 攻击属性，削减对方**耐力**；用于反击链第 1/3/5… 段 |
| `Bite` | int | 牙钳 | 攻击属性，同样削减对方**耐力**；用于首击与反击链第 2/4… 段 |
| `Damage` | int | 伤害 | 隐藏属性：仅在**暴击时**加到本次伤害上 |
| `Deadliness` | int | 致命 | 隐藏属性：暴击率（%），仅对角力/牙钳攻击判定 |
| `Cripple` | int | 致残 | 隐藏属性：暴击且未被招架时，按 (致命+致残)% 概率造成一处随机新伤 |
| `Defense` | int | 防御 | 隐藏属性：招架率（%）；招架减免本次伤害，并抵消暴击的耐久损伤与致残 |
| `DamageReduce` | int | 减伤 | 隐藏属性：招架成功时从本次伤害中扣减（不招架不生效） |
| `Counter` | int | 反击 | 隐藏属性：反击概率（%），每连锁一段递减 5% |
| `Skill` | string | 促织技能 | 战斗技能枚举名（见下表），无技能时为 `None` |
| `Injury` | object | 伤势 | 非负值，正数=受伤程度，按对应属性削弱蛐蛐（见下） |
| `IsFail` | bool | 战败 | 耐力/斗性/耐久任一耗尽即为 true（`Final` 中有意义） |
| `IsDie` | bool | 战死 | 耐久归零，促织死亡（`Final` 中有意义） |

各属性在战斗公式中的确切作用（暴击/招架/反击链/回合流程）见 `docs/促织战斗机制.md`。

`Injury` 子字段：`Hp`（耐力伤势）、`Sp`（斗性伤势）、`Vigor`（气势伤势）、`Strength`（角力伤势）、`Bite`（牙钳伤势）。属性类伤势每项 −1 点对应属性，耐力/斗性伤势每项 −5 点上限（`RandomNewInjury`）。`Initial` 中的伤势是本局开始前就有的旧伤，`Final` 与 `Initial` 的差值是本局新受的伤。

## Skill 枚举

`Skill` 是后端枚举 `ECricketCombatSkillType` 的名字。枚举值与游戏内中文技能名对照如下（按枚举顺序对应 `CricketSkill_language.txt` 的 Name_0~Name_21，即从枚举值 1 开始依次对应，此对应关系未逐一实测）：

| 枚举名 | 中文名（推断） |
|---|---|
| `None` | 无技能 |
| `ExtraWager` | 让手 |
| `HalfFallenCritical` | 毒锥 |
| `AdvanceParry` | 招架 |
| `NormalAttackAlwaysVigor` | 摄魂 |
| `AvoidCriticalParry` | 驰骋 |
| `AddCriticalDamage` | 养剑 |
| `RoundStartMakeDamage` | 煌甲 |
| `CounterDoubleDamage` | 勇烈 |
| `CombatStartMakeDamage` | 赤煞 |
| `AcceptDamageRecover` | 无相 |
| `CounterAddStrength` | 反戈 |
| `MutualDamage` | 舍身 |
| `AttackAddBite` | 破势 |
| `ParryMakeDamage` | 百战 |
| `HalfFallenAddProperty` | 王血 |
| `RoundStartAddProperty` | 异血 |
| `CriticalRecover` | 幻形 |
| `VigorAddVigor` | 极势 |
| `PreventSkill` | 净天 |
| `RoundStartReduceProperty` | 威严 |
| `LoopCriticalParry` | 焚莲 |
| `BeHitAddProperty` | 逆命 |

## 完整示例

```json
{
  "Kind": "UiMatch",
  "Time": "2026-07-30 21:07:03",
  "Match": 1,
  "ResultText": "SelfWin",
  "Self": {
    "Name": "紫牙青",
    "ColorId": 109,
    "PartId": 66,
    "Initial": {
      "Grade": 0,
      "Hp": "120/120",
      "Sp": "100/100",
      "Durability": "60/80",
      "Vigor": 55, "Strength": 40, "Bite": 48,
      "Damage": 10, "Deadliness": 5, "Cripple": 3,
      "Defense": 8, "DamageReduce": 4, "Counter": 6,
      "Skill": "AdvanceParry",
      "Injury": { "Hp": 0, "Sp": 1, "Vigor": 0, "Strength": 0, "Bite": 0 },
      "IsFail": false, "IsDie": false
    },
    "Final": {
      "Grade": 0,
      "Hp": "84/120",
      "Sp": "100/100",
      "Durability": "52/80",
      "Vigor": 55, "Strength": 40, "Bite": 48,
      "Damage": 10, "Deadliness": 5, "Cripple": 3,
      "Defense": 8, "DamageReduce": 4, "Counter": 6,
      "Skill": "AdvanceParry",
      "Injury": { "Hp": 1, "Sp": 1, "Vigor": 0, "Strength": 0, "Bite": 1 },
      "IsFail": false, "IsDie": false
    }
  },
  "Enemy": { "Name": "...", "ColorId": 0, "PartId": 0, "Initial": { "...": "..." }, "Final": { "...": "..." } }
}
```

## 备注

- 中文属性名取自游戏官方文本（`ui_language.txt` 的 `LK_Cricket_Property_*` / `LK_Cricket_HiddenProperty_*`）。
- 三条战败资源的判定来自游戏逻辑：`IsHalfFailHp/IsHalfFailSp/IsHalfFailDurability`（降至一半触发半败类技能）、归零战败。
- 数据捕获点：前端 `CricketCombatContext.Simulate()` 前后快照 + `CricketCombatBlackBoard.StartCombat()` 取双方名字与归属。
- 除 `Hp`/`Sp`/`Durability` 为 `"当前/上限"` 字符串外，数值均为 int；`Time` 为本机时钟，精确到秒。
