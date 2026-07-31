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

// UiMatchResult 是解析出来的一条对局结果（只存种类名与获胜方，不存完整快照）。
type UiMatchResult struct {
	Time       string
	SelfName   string
	EnemyName  string
	WinnerName sql.NullString // ResultText 为 Unknown 时为 NULL，不计入胜场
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
			enemy_name TEXT NOT NULL,
			winner_name TEXT
		)`,
		`CREATE INDEX IF NOT EXISTS idx_uimr_pair ON ui_match_results(self_name, enemy_name)`,
		`CREATE INDEX IF NOT EXISTS idx_uimr_winner ON ui_match_results(winner_name)`,
	}
	for _, stmt := range stmts {
		if _, err := s.db.Exec(stmt); err != nil {
			return err
		}
	}
	return nil
}

// uiMatchLine 用于从 jsonl 行里解析 UiMatch 的种类名与胜负。
type uiMatchLine struct {
	Kind       string `json:"Kind"`
	Time       string `json:"Time"`
	ResultText string `json:"ResultText"`
	Self       struct {
		Name string `json:"Name"`
	} `json:"Self"`
	Enemy struct {
		Name string `json:"Name"`
	} `json:"Enemy"`
}

// AddRecord 原样存档一条 jsonl 记录；UiMatch 额外解析写入 ui_match_results。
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

	if head.Kind != "UiMatch" {
		return nil
	}
	var m uiMatchLine
	if err := json.Unmarshal([]byte(line), &m); err != nil {
		return err
	}
	winner := sql.NullString{}
	switch m.ResultText {
	case "SelfWin":
		winner = sql.NullString{String: m.Self.Name, Valid: true}
	case "EnemyWin":
		winner = sql.NullString{String: m.Enemy.Name, Valid: true}
	}
	_, err := s.db.Exec(
		`INSERT INTO ui_match_results(time, self_name, enemy_name, winner_name) VALUES(?,?,?,?)`,
		m.Time, m.Self.Name, m.Enemy.Name, winner,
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

// Winrate 计算 self 种类对 enemy 种类的历史胜率（两个方向的对局都计入）。
// total 只统计已知胜负的局（winner_name 非 NULL）；无记录时返回 total=0。
func (s *Store) Winrate(self, enemy string) (wins int, total int, err error) {
	row := s.db.QueryRow(
		`SELECT
			COALESCE(SUM(CASE WHEN winner_name = ? THEN 1 ELSE 0 END), 0),
			COUNT(*)
		FROM ui_match_results
		WHERE winner_name IS NOT NULL
			AND ((self_name = ? AND enemy_name = ?) OR (self_name = ? AND enemy_name = ?))`,
		self, self, enemy, enemy, self,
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
