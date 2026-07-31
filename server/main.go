package main

import (
	"flag"
	"log/slog"
	"os"

	"github.com/gin-gonic/gin"
)

func main() {
	addr := flag.String("addr", "127.0.0.1:8080", "监听地址")
	dbPath := flag.String("db", "ququ.db", "SQLite 数据库文件路径")
	importPath := flag.String("import", "", "启动前导入存量 jsonl 数据文件路径（可选）")
	flag.Parse()

	// 统一日志：带级别的文本格式（time level msg key=value...）
	slog.SetDefault(slog.New(slog.NewTextHandler(os.Stderr, &slog.HandlerOptions{Level: slog.LevelInfo})))

	store, err := OpenStore(*dbPath)
	if err != nil {
		slog.Error("打开数据库失败", "err", err)
		os.Exit(1)
	}
	defer store.Close()

	if *importPath != "" {
		n, err := store.ImportJsonl(*importPath)
		if err != nil {
			slog.Error("导入失败", "path", *importPath, "err", err)
			os.Exit(1)
		}
		slog.Info("存量数据导入完成", "path", *importPath, "imported", n)
	}

	r := gin.Default()
	h := &Handlers{Store: store}
	r.POST("/api/records", h.PostRecords)
	r.GET("/api/winrate", h.GetWinrate)
	r.GET("/api/stats", h.GetStats)

	slog.Info("ququ-server 启动", "addr", *addr, "db", *dbPath)
	if err := r.Run(*addr); err != nil {
		slog.Error("服务器启动失败", "err", err)
		os.Exit(1)
	}
}
