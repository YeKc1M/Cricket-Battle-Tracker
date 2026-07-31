# ququ-server

斗蛐蛐数据本地服务器：接收 ququ-data Mod 实时上报的战斗记录，存 SQLite，并按蛐蛐种类（名字）提供历史胜率查询。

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

每条原样写入 `raw_records`；`Kind == "UiMatch"` 的额外解析双方种类名和获胜方写入 `ui_match_results`。返回 `{"saved": n, "failed": m}`（格式坏的行计入 failed，其余照常入库）。

### `GET /api/winrate?self=<种类名>&enemy=<种类名>`

按种类名查询历史胜率，两个方向的对局都计入：

- `wins`：双方为 {self, enemy} 且 `winner_name = self` 的条数
- `total`：双方为 {self, enemy} 且胜负已知（`winner_name` 非 NULL）的条数
- `winRate = wins / total`；无记录时为 `null`

```json
{ "self": "紫牙青", "enemy": "三段锦", "wins": 2, "total": 4, "winRate": 0.5 }
```

### `GET /api/stats`

各 Kind 记录条数与 `ui_match_results` 总数，用于排查同步是否正常。

## 数据表

- `raw_records(id, kind, time, raw_json, created_at)`：原样存档所有上报记录。
- `ui_match_results(id, time, self_name, enemy_name, winner_name)`：只存 UiMatch 的对局结果（双方种类名 + 获胜方种类名），不是完整快照。`winner_name` 为 NULL 表示胜负未知。索引：`idx_uimr_pair(self_name, enemy_name)`、`idx_uimr_winner(winner_name)`。

## Mod 端配置

Mod 默认上报到 `http://127.0.0.1:8080`；在游戏根目录 `Mod/ququ-data/server_url.txt` 写一行地址可覆盖（如 `http://192.168.1.10:8080`）。上报是 fire-and-forget：服务器掉线即丢弃该条，不重试、不补传；本地 `cricket_battles.jsonl` 仅作 debug 用途。
