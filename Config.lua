return {
	Title = "ququ-data",
	Author = "ququ",
	Version = "0.7.1.0",
	Description = "本地开发的数据 Mod：记录每场斗蛐蛐的双方信息、初始/结束状态和胜负，上报 ququ-server（Debug模式下额外写入本地 Mod/ququ-data/cricket_battles.jsonl）；在斗蛐蛐选将界面显示背包蛐蛐对当前敌方蛐蛐的历史胜率；在大地图悬停村庄时显示该村元鸡领养信息（名字与属性加成）；按 F11 打开促织模拟对战调试页（双方可指定背包蛐蛐或任意品种模板，批量模拟并逐场上报）；促织灵性每满100弹出窗口自选成长属性（可在设置关闭恢复随机）。",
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
		[4] = {
			SettingType = "Toggle",
			Key = "ShowChickenAdoptInfo",
			DisplayName = "元鸡领养信息",
			Description = "开启后在大地图悬停村庄时显示该村是否可以领养元鸡：可领养时显示元鸡名字和属性加成，已被领养则显示已被领养。",
			DefaultValue = true,
		},
		[5] = {
			SettingType = "Toggle",
			Key = "SpiritGrowthChoice",
			DisplayName = "灵性成长自选",
			Description = "开启后促织灵性每满100不再随机成长，改为弹出窗口让玩家自选要成长的属性（选择前成长保留在队列里）；关闭恢复原版随机。",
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
