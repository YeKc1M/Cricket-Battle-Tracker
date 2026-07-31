package main

import (
	"flag"
	"log"

	"github.com/gin-gonic/gin"
)

func main() {
	addr := flag.String("addr", "127.0.0.1:8080", "监听地址")
	dbPath := flag.String("db", "ququ.db", "SQLite 数据库文件路径")
	importPath := flag.String("import", "", "启动前导入存量 jsonl 数据文件路径（可选）")
	flag.Parse()

	store, err := OpenStore(*dbPath)
	if err != nil {
		log.Fatalf("打开数据库失败: %v", err)
	}
	defer store.Close()

	if *importPath != "" {
		n, err := store.ImportJsonl(*importPath)
		if err != nil {
			log.Fatalf("导入 %s 失败: %v", *importPath, err)
		}
		log.Printf("已从 %s 导入 %d 条记录", *importPath, n)
	}

	r := gin.Default()
	h := &Handlers{Store: store}
	r.POST("/api/records", h.PostRecords)
	r.GET("/api/winrate", h.GetWinrate)
	r.GET("/api/stats", h.GetStats)

	log.Printf("ququ-server 监听 %s，数据库 %s", *addr, *dbPath)
	if err := r.Run(*addr); err != nil {
		log.Fatalf("服务器启动失败: %v", err)
	}
}
