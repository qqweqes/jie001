using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CadPlugins.Services
{
    /// <summary>
    /// 「配置1/配置2」列下拉候选数据来源；可由 HTTP 等方式实现。<see cref="EmptyCustomColumnOptionProvider"/> 返回空列表。
    /// </summary>
    public interface ICustomColumnOptionProvider
    {
        /// <summary>
        /// 按配置键（如 Custom1）拉取可选字符串列表；暂无接口时为空。
        /// </summary>
        Task<IReadOnlyList<string>> GetOptionsAsync(string columnKey);
    }

    /// <summary>
    /// 占位实现：不返回任何下拉项；用户仍可手输并按子串筛选空列表。
    /// </summary>
    public sealed class EmptyCustomColumnOptionProvider : ICustomColumnOptionProvider
    {
        public Task<IReadOnlyList<string>> GetOptionsAsync(string columnKey)
        {
            var list = Array.Empty<string>();
            return Task.FromResult((IReadOnlyList<string>)list);
        }
    }
}
