return {
	Title = "ququ-data",
	Author = "ququ",
	Version = "0.6.2.0",
	Description = "本地开发的数据 Mod：记录每场斗蛐蛐的双方信息、初始/结束状态和胜负，上报 ququ-server（Debug模式下额外写入本地 Mod/ququ-data/cricket_battles.jsonl）；在斗蛐蛐选将界面显示背包蛐蛐对当前敌方蛐蛐的历史胜率；按 F11 打开促织模拟对战调试页（双方可指定背包蛐蛐或任意品种模板，批量模拟并逐场上报）。",
	BackendPlugins = {
		[1] = "QuquDataBackend.dll",
	},
	FrontendPlugins = {
		[1] = "QuquDataFrontend.dll",
	},
	-- FileId 必须是非零固定值：为 0 时游戏每次扫描都重新分配临时 id（两次扫描会在 1/2 间来回跳），
	-- 导致 ModSettings.Lua 里存的 0_1 与实际注册的 0_2 不一致，保存设置时游戏自身抛 KeyNotFoundException。
	-- 固定为 1 后与 SaveGames/ModSettings.Lua 的 ModNameToTempFileIdCache(ququ-data=1) / ModOrder(0_1) 对齐。
	FileId = 1,
	Source = 0,
	GameVersion = "1.0.7.0",
	DefaultSettings = {
		[1] = {
			SettingType = "Toggle",
			Key = "DebugMode",
			DisplayName = "Debug模式",
			Description = "开启后额外将每场斗蛐蛐记录追加写入 Mod/ququ-data/cricket_battles.jsonl（仅调试用）；关闭时只上报服务器。",
			DefaultValue = false,
		},
		[2] = {
			SettingType = "Toggle",
			Key = "ShowCatchCount",
			DisplayName = "抓蛐蛐数量显示",
			Description = "开启后抓蛐蛐页面每个捕捉栏位显示该种类持有数量（背包+蛰室存活数）。",
			DefaultValue = true,
		},
		[3] = {
			SettingType = "Toggle",
			Key = "HighlightInjuredCricket",
			DisplayName = "蛰室受伤高亮",
			Description = "开启后蛰室选择蛐蛐列表里，受伤（耐久未满或属性带伤）的蛐蛐名称显示为红色。",
			DefaultValue = true,
		},
	},
	TagList = {
		[1] = "Extensions",
	},
	Visibility = 0,
	UpdateLogList = { },
	ChangeConfig = false,
	HasArchive = false,
	NeedRestartWhenSettingChanged = false,
}
