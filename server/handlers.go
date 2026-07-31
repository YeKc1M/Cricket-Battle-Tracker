package main

import (
	"log/slog"
	"net/http"
	"strconv"

	"github.com/gin-gonic/gin"
)

// Handlers 持有 Store，实现各 HTTP 接口。
type Handlers struct {
	Store *Store
}

// postRecordsRequest 是 POST /api/records 的请求体，lines 为 jsonl 行（单行也走批量格式）。
type postRecordsRequest struct {
	Lines []string `json:"lines"`
}

// PostRecords 接收 Mod 上报的记录；格式坏的行记日志后跳过，其余照常入库。
func (h *Handlers) PostRecords(c *gin.Context) {
	var req postRecordsRequest
	if err := c.ShouldBindJSON(&req); err != nil || len(req.Lines) == 0 {
		c.JSON(http.StatusBadRequest, gin.H{"error": "请求体应为 {\"lines\": [...]} 且非空"})
		return
	}
	saved, failed := 0, 0
	for i, line := range req.Lines {
		if err := h.Store.AddRecord(line); err != nil {
			failed++
			slog.Warn("丢弃格式坏的记录", "index", i, "err", err, "content", snippet(line))
		} else {
			saved++
		}
	}
	c.JSON(http.StatusOK, gin.H{"saved": saved, "failed": failed})
}

// GetWinrate 按蛐蛐种类 id 对查询历史胜率：
// GET /api/winrate?selfColor=<体色id>&selfPart=<部位id>&enemyColor=<体色id>&enemyPart=<部位id>
// id 是 Config.CricketParts 配置索引；促织王的体色 id 为 -1。
func (h *Handlers) GetWinrate(c *gin.Context) {
	selfColorId, err1 := strconv.Atoi(c.Query("selfColor"))
	selfPartId, err2 := strconv.Atoi(c.Query("selfPart"))
	enemyColorId, err3 := strconv.Atoi(c.Query("enemyColor"))
	enemyPartId, err4 := strconv.Atoi(c.Query("enemyPart"))
	if err1 != nil || err2 != nil || err3 != nil || err4 != nil {
		c.JSON(http.StatusBadRequest, gin.H{"error": "缺少或非数字的 selfColor/selfPart/enemyColor/enemyPart 参数"})
		return
	}
	wins, total, err := h.Store.WinrateByIds(selfColorId, selfPartId, enemyColorId, enemyPartId)
	if err != nil {
		c.JSON(http.StatusInternalServerError, gin.H{"error": err.Error()})
		return
	}
	var winrate *float64
	if total > 0 {
		v := float64(wins) / float64(total)
		winrate = &v
	}
	c.JSON(http.StatusOK, gin.H{
		"selfColor":  selfColorId,
		"selfPart":   selfPartId,
		"enemyColor": enemyColorId,
		"enemyPart":  enemyPartId,
		"wins":       wins,
		"total":      total,
		"winRate":    winrate, // total 为 0 时是 null
	})
}

// GetStats 返回各类记录条数，便于排查同步是否正常。
func (h *Handlers) GetStats(c *gin.Context) {
	byKind, uiMatchResults, err := h.Store.Stats()
	if err != nil {
		c.JSON(http.StatusInternalServerError, gin.H{"error": err.Error()})
		return
	}
	c.JSON(http.StatusOK, gin.H{
		"rawRecords":     byKind,
		"uiMatchResults": uiMatchResults,
	})
}
