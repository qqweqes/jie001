using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gssoft.Gscad.Runtime;

// 浩辰 CAD 2025：注册 WMS0STAT / WMS0SEL 等（与插件1 的 LC*、CadPlugins.dll 区分）
[assembly: CommandClass(typeof(CadPlugins.Commands.PluginCommands))]

// 有关程序集的一般信息由以下
// 控制。更改这些特性值可修改
// 与程序集关联的信息。
[assembly: AssemblyTitle("WMS 物流设备统计")]
[assembly: AssemblyDescription("WMS：主命令 WMS0STAT、WMS0SEL（联想尽量靠前）；WMSEXPT/WMSADDATT 为辅助命令")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("WMS 物流设备统计")]
[assembly: AssemblyCopyright("Copyright ©  2026")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

// 将 ComVisible 设置为 false 会使此程序集中的类型
//对 COM 组件不可见。如果需要从 COM 访问此程序集中的类型123
//请将此类型的 ComVisible 特性设置为 true。
[assembly: ComVisible(false)]

// 如果此项目向 COM 公开，则下列 GUID 用于类型库的 ID
[assembly: Guid("0578fb3b-dd64-4a54-a753-a93bf95bf804")]

// 程序集的版本信息由下列四个值组成: 
//
//      主版本
//      次版本
//      生成号
//      修订号
//
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
