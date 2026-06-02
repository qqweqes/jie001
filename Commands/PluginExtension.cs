using CadPlugins.Services;
using Gssoft.Gscad.Runtime;

namespace CadPlugins.Commands
{
    /// <summary>
    /// 浩辰加载/卸载时调用；关闭 CAD 时在 Terminate 中自动登出。
    /// </summary>
    public class PluginExtension : IExtensionApplication
    {
        public void Initialize()
        {
            // 插件加载时可选初始化
        }

        public void Terminate()
        {
            AuthService.Logout();
        }
    }
}
