## UI 库：TKCode.Arc

- 界面使用 Avalonia 12.2.1 + TKCode.Arc。不要使用 WPF 或 WinUI 的 API。
- 启动：AppBuilder.UseArc(arc => arc.UseArcControls())；切换主题：ArcTheme.Apply(t => t.Appearance(...))。
- Arc 控件使用 xmlns:arc="https://github.com/AIDotNet/TKCode.Arc"（arc:Button、arc:Input 等）。
- 只使用组件文档页面或 API 表格中列出的属性、事件与枚举值。
- 颜色、圆角、间距与字体：XAML 中使用 {arc:ArcDesignTokenResource Name}，代码中使用 ArcTokens.Bind。
  永远不要硬编码颜色。
- 表单：使用带有 Label 与 Description 的 arc:Input / arc:Select / arc:Switch；错误通过 ErrorMessage
  或被绑定属性上的数据验证显示。
- 动效：Arc 控件会自行产生动画。对于自定义控件，请在 ^:motion-full 与
  ^:motion-reduced 下声明过渡，并设置 arc:ArcMotion.Tracks="True"。
- 视图模型使用 CommunityToolkit.Mvvm（[ObservableProperty]、[RelayCommand]）。
- 组件文档：https://docs.tkcode.si/llms-full.txt（每个页面都有 Markdown 版本，例如
  https://docs.tkcode.si/zh-CN/components/button.md）
  
## 开发

- 参考`D:\股市风云`，我是一个炒股人员，现在要做一个工具方便我做策略选股
- 我想用net10 + TKCode.Arc库做一个漂亮的带图表的助手，要求有数据库，有python环境，因为tkshare等股票库更方便，能够随时增加脚本和交互
- 现在帮我组织这个炒股工具，能切换主题，能充分利用TKCode.Arc的主题和控件以及类似TKCode.Arc.Blocks这样的扩展控件
- 设计一套脑图工作流让我方便手动拖拽设计策略，以及可以查看每个股市板块的上下游等等各种信息
- 可以输出报告，查看报告