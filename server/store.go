package main

import (
	"bufio"
	"database/sql"
	"encoding/json"
	"log/slog"
	"os"
	"strings"
	"time"

	_ "modernc.org/sqlite"
)

// Store 封装 SQLite 读写。
type Store struct {
	db *sql.DB
}

// UiMatchResult 是解析出来的一条对局结果（存种类名便于排查，种类 id 对用于胜率统计，不存完整快照）。
type UiMatchResult struct {
	Time       string
	SelfName   string
	EnemyName  string
	WinnerName sql.NullString // ResultText 为 Unknown 时为 NULL，不计入胜场
	// 种类标识：Config.CricketParts 配置索引；组合蛐蛐=体色+部位，促织王 ColorId=-1，记录缺失时为 -1
	SelfColorId  int
	SelfPartId   int
	EnemyColorId int
	EnemyPartId  int
	WinnerColorId sql.NullInt64 // 与 WinnerName 同步为 NULL
	WinnerPartId  sql.NullInt64
}

func OpenStore(path string) (*Store, error) {
	db, err := sql.Open("sqlite", path)
	if err != nil {
		return nil, err
	}
	// SQLite 单写者，避免并发写冲突
	db.SetMaxOpenConns(1)
	s := &Store{db: db}
	if err := s.migrate(); err != nil {
		db.Close()
		return nil, err
	}
	return s, nil
}

func (s *Store) Close() error { return s.db.Close() }

func (s *Store) migrate() error {
	stmts := []string{
		`CREATE TABLE IF NOT EXISTS raw_records (
			id INTEGER PRIMARY KEY AUTOINCREMENT,
			kind TEXT NOT NULL,
			time TEXT,
			raw_json TEXT NOT NULL,
			created_at TEXT NOT NULL
		)`,
		`CREATE TABLE IF NOT EXISTS ui_match_results (
			id INTEGER PRIMARY KEY AUTOINCREMENT,
			time TEXT,
			self_name TEXT NOT NULL,
			self_color_id INTEGER NOT NULL DEFAULT -1,
			self_part_id INTEGER NOT NULL DEFAULT -1,
			enemy_name TEXT NOT NULL,
			enemy_color_id INTEGER NOT NULL DEFAULT -1,
			enemy_part_id INTEGER NOT NULL DEFAULT -1,
			winner_name TEXT,
			winner_color_id INTEGER,
			winner_part_id INTEGER
		)`,
		`CREATE INDEX IF NOT EXISTS idx_uimr_pair ON ui_match_results(self_color_id, self_part_id, enemy_color_id, enemy_part_id)`,
	}
	for _, stmt := range stmts {
		if _, err := s.db.Exec(stmt); err != nil {
			return err
		}
	}
	return nil
}

// uiMatchLine 用于从 jsonl 行里解析 UiMatch 的种类名、种类 id 与胜负。
type uiMatchLine struct {
	Kind       string `json:"Kind"`
	Time       string `json:"Time"`
	ResultText string `json:"ResultText"`
	Self       struct {
		Name    string `json:"Name"`
		ColorId *int   `json:"ColorId"`
		PartId  *int   `json:"PartId"`
	} `json:"Self"`
	Enemy struct {
		Name    string `json:"Name"`
		ColorId *int   `json:"ColorId"`
		PartId  *int   `json:"PartId"`
	} `json:"Enemy"`
}

// idOrMinus1 把可缺失的 id 字段规整为 int：记录里没有该字段时记 -1。
func idOrMinus1(p *int) int {
	if p == nil {
		return -1
	}
	return *p
}

// AddRecord 原样存档一条 jsonl 记录；UiMatch 与 SimBattle 额外解析写入 ui_match_results。
// SimBattle（批量模拟）与 UiMatch 战斗机制等价（同一 CricketCombatContext 引擎），字段结构兼容 uiMatchLine。
func (s *Store) AddRecord(line string) error {
	var head struct {
		Kind string `json:"Kind"`
		Time string `json:"Time"`
	}
	if err := json.Unmarshal([]byte(line), &head); err != nil {
		return err
	}
	now := time.Now().Format("2006-01-02 15:04:05")
	if _, err := s.db.Exec(
		`INSERT INTO raw_records(kind, time, raw_json, created_at) VALUES(?,?,?,?)`,
		head.Kind, head.Time, line, now,
	); err != nil {
		return err
	}

	if head.Kind != "UiMatch" && head.Kind != "SimBattle" {
		return nil
	}
	var m uiMatchLine
	if err := json.Unmarshal([]byte(line), &m); err != nil {
		return err
	}
	selfColorId := idOrMinus1(m.Self.ColorId)
	selfPartId := idOrMinus1(m.Self.PartId)
	enemyColorId := idOrMinus1(m.Enemy.ColorId)
	enemyPartId := idOrMinus1(m.Enemy.PartId)
	winner := sql.NullString{}
	var winnerColorId, winnerPartId sql.NullInt64
	switch m.ResultText {
	case "SelfWin":
		winner = sql.NullString{String: m.Self.Name, Valid: true}
		winnerColorId = sql.NullInt64{Int64: int64(selfColorId), Valid: true}
		winnerPartId = sql.NullInt64{Int64: int64(selfPartId), Valid: true}
	case "EnemyWin":
		winner = sql.NullString{String: m.Enemy.Name, Valid: true}
		winnerColorId = sql.NullInt64{Int64: int64(enemyColorId), Valid: true}
		winnerPartId = sql.NullInt64{Int64: int64(enemyPartId), Valid: true}
	}
	_, err := s.db.Exec(
		`INSERT INTO ui_match_results(
			time, self_name, self_color_id, self_part_id,
			enemy_name, enemy_color_id, enemy_part_id,
			winner_name, winner_color_id, winner_part_id
		) VALUES(?,?,?,?,?,?,?,?,?,?)`,
		m.Time, m.Self.Name, selfColorId, selfPartId,
		m.Enemy.Name, enemyColorId, enemyPartId,
		winner, winnerColorId, winnerPartId,
	)
	return err
}

// ImportJsonl 逐行导入存量 jsonl 文件，返回成功导入的条数；格式坏的行记日志后跳过。
func (s *Store) ImportJsonl(path string) (int, error) {
	f, err := os.Open(path)
	if err != nil {
		return 0, err
	}
	defer f.Close()

	count := 0
	lineNo := 0
	scanner := bufio.NewScanner(f)
	scanner.Buffer(make([]byte, 1024*1024), 1024*1024)
	for scanner.Scan() {
		lineNo++
		line := strings.TrimSpace(scanner.Text())
		if line == "" {
			continue
		}
		if err := s.AddRecord(line); err != nil {
			slog.Warn("导入行失败，已跳过", "line", lineNo, "err", err, "content", snippet(line))
			continue
		}
		count++
	}
	return count, scanner.Err()
}

// snippet 截断过长的 jsonl 行，用于日志输出。
func snippet(line string) string {
	const max = 120
	if len(line) > max {
		return line[:max] + "..."
	}
	return line
}

// WinrateByIds 按种类 id 对计算历史胜率：self（体色,部位）对 enemy（体色,部位），两个方向的对局都计入。
// 促织王的 ColorId 为 -1。total 只统计已知胜负的局（winner_name 非 NULL）；无记录时返回 total=0。
// 没有 id 的旧记录（-1,-1）不会匹配任何合法 id 对（合法部位 id 均 >= 0），自然不计入。
func (s *Store) WinrateByIds(selfColorId, selfPartId, enemyColorId, enemyPartId int) (wins int, total int, err error) {
	row := s.db.QueryRow(
		`SELECT
			COALESCE(SUM(CASE WHEN winner_color_id = ? AND winner_part_id = ? THEN 1 ELSE 0 END), 0),
			COUNT(*)
		FROM ui_match_results
		WHERE winner_name IS NOT NULL
			AND ((self_color_id = ? AND self_part_id = ? AND enemy_color_id = ? AND enemy_part_id = ?)
				OR (self_color_id = ? AND self_part_id = ? AND enemy_color_id = ? AND enemy_part_id = ?))`,
		selfColorId, selfPartId,
		selfColorId, selfPartId, enemyColorId, enemyPartId,
		enemyColorId, enemyPartId, selfColorId, selfPartId,
	)
	err = row.Scan(&wins, &total)
	return wins, total, err
}

// Stats 返回 raw_records 按 Kind 分组的条数和 ui_match_results 总条数。
func (s *Store) Stats() (byKind map[string]int, uiMatchResults int, err error) {
	byKind = map[string]int{}
	rows, err := s.db.Query(`SELECT kind, COUNT(*) FROM raw_records GROUP BY kind`)
	if err != nil {
		return nil, 0, err
	}
	defer rows.Close()
	for rows.Next() {
		var kind string
		var n int
		if err := rows.Scan(&kind, &n); err != nil {
			return nil, 0, err
		}
		byKind[kind] = n
	}
	if err := rows.Err(); err != nil {
		return nil, 0, err
	}
	err = s.db.QueryRow(`SELECT COUNT(*) FROM ui_match_results`).Scan(&uiMatchResults)
	return byKind, uiMatchResults, err
}
