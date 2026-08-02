# ququ-server

斗蛐蛐数据本地服务器：接收 ququ-data Mod 实时上报的战斗记录，存 SQLite，并按蛐蛐种类 id（ColorId/PartId）提供历史胜率查询。

## 构建与启动

```bash
go build -o ququ-server.exe .

./ququ-server.exe                                   # 默认监听 127.0.0.1:8080，数据库 ququ.db
./ququ-server.exe -import ../docs/cricket_battles.jsonl   # 启动前导入存量 jsonl 数据
./ququ-server.exe -addr 127.0.0.1:9000 -db data.db  # 可选参数
```

依赖通过 Go module 拉取；国内网络可用 `GOPROXY=https://goproxy.cn,direct`。

## 接口

### `POST /api/records`

Mod 上报记录（三种 Kind 都收）。Body：

```json
{ "lines": ["{\"Kind\":\"UiMatch\",...}", "..."] }
```

每条原样写入 `raw_records`；`Kind == "UiMatch"` 与 `Kind == "SimBattle"`（批量模拟，与真实对战同一战斗引擎）的额外解析双方种类名/种类 id 和获胜方写入 `ui_match_results`。返回 `{"saved": n, "failed": m}`（格式坏的行计入 failed，其余照常入库）。

### `GET /api/winrate?selfColor=<体色id>&selfPart=<部位id>&enemyColor=<体色id>&enemyPart=<部位id>`

按种类 id 对查询历史胜率，两个方向的对局都计入。id 是游戏 `Config.CricketParts` 配置索引（体色 109~144，部位/促织王 0~108）；促织王占体色槽位（`ColorId`=王自身 id 1~21、`PartId`=0），呆物为 (0,0)，读取失败才为 -1：

- `wins`：双方为 {self, enemy} 且获胜方 id 对 = self 的条数
- `total`：双方为 {self, enemy} 且胜负已知（`winner_name` 非 NULL）的条数
- `winRate = wins / total`；无记录时为 `null`

```json
{ "selfColor": 139, "selfPart": 42, "enemyColor": 14, "enemyPart": 0, "wins": 2, "total": 4, "winRate": 0.5 }
```

### `GET /api/stats`

各 Kind 记录条数与 `ui_match_results` 总数，用于排查同步是否正常。

## 数据表

- `raw_records(id, kind, time, raw_json, created_at)`：原样存档所有上报记录。
- `ui_match_results(id, time, self_name, self_color_id, self_part_id, enemy_name, enemy_color_id, enemy_part_id, winner_name, winner_color_id, winner_part_id)`：存 UiMatch 与 SimBattle 的对局结果（双方种类名 + 种类 id 对 + 获胜方），不是完整快照。种类 id 是 `Config.CricketParts` 配置索引（体色 + 部位），促织王 `color_id`=王自身 id 1~21 且 `part_id`=0，呆物为 (0,0)，记录缺 id 字段时存 -1。`winner_*` 为 NULL 表示胜负未知。索引：`idx_uimr_pair(self_color_id, self_part_id, enemy_color_id, enemy_part_id)`。

## Mod 端配置

Mod 默认上报到 `http://127.0.0.1:8080`；在游戏根目录 `Mod/ququ-data/server_url.txt` 写一行地址可覆盖（如 `http://192.168.1.10:8080`）。上报是 fire-and-forget：服务器掉线即丢弃该条，不重试、不补传；本地 `cricket_battles.jsonl` 仅作 debug 用途。
