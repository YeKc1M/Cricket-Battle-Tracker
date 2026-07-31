return {
	Title = "ququ-data",
	Author = "ququ",
	Version = "0.5.2.0",
	Description = "本地开发的数据 Mod：记录每场斗蛐蛐的双方信息、初始/结束状态和胜负，输出到 Mod/ququ-data/cricket_battles.jsonl 并上报 ququ-server；在斗蛐蛐选将界面显示背包蛐蛐对当前敌方蛐蛐的历史胜率。",
	BackendPlugins = {
		[1] = "QuquDataBackend.dll",
	},
	FrontendPlugins = {
		[1] = "QuquDataFrontend.dll",
	},
	FileId = 0,
	Source = 0,
	GameVersion = "1.0.7.0",
	DefaultSettings = { },
	TagList = {
		[1] = "Extensions",
	},
	Visibility = 0,
	UpdateLogList = { },
	ChangeConfig = false,
	HasArchive = false,
	NeedRestartWhenSettingChanged = false,
}
