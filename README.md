# CinemaAtlas

CinemaAtlas 是独立的中文优先 WPF 影视资料库，数据目录固定与程序代码分离：

`D:\CinemaAtlas\Data`

## 当前能力

- 人物中心：按演员、导演、编剧、制片、配音和主创筛选作品。
- 作品资料与本地文件分离；没有电影文件也可以先建立在线资料。
- 支持电影、电视剧、季、集和同一作品的多个本地文件版本。
- 扫描本地文件时按 IMDb 编号、标题、年份和 `S01E02` 尝试匹配，并保留待复核提示。
- 中文标题、简介、人物和按钮作为主显示；原文作为副标题或原文字段保存。
- 排行榜同时支持公共指标和本机统计，来源、市场和采集时间始终可见。
- 断网时已保存的 SQLite 资料、本地播放和个人统计仍可使用。

## 资料源

TMDb、TVmaze、OMDb 和 Bangumi 已提供可选适配器。豆瓣、猫眼、KOBIS 和 IMDb 数据集在设置页显示来源状态，后续可以按授权和接口条件继续接入。不同来源的评分、投票、热度和票房不会默认混合；票房按市场分别保存。

TMDb、OMDb、KOBIS key 在设置页保存为当前 Windows 用户可解密的 DPAPI 内容，不写入明文 JSON。也可以使用 `TMDB_API_KEY` 等环境变量作为后续部署脚本的输入，但应用设置页是推荐入口。

## 构建与测试

```powershell
dotnet restore CinemaAtlas.sln
dotnet build CinemaAtlas.sln --no-restore --nologo -v:minimal
dotnet test CinemaAtlas.sln --no-restore --nologo -v:minimal
```

首次启动会导入离线模拟资料，用于验证诺兰、周星驰多重身份、日韩动画、欧美电影、多季电视剧、无本地文件作品和多维排行榜。
