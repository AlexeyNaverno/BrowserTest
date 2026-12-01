using OnlyProxyBrowser.Core.Models;

namespace OnlyProxyBrowser.Services;

public interface IProxyProfileStore
{
    Task<ProxyProfile?> LoadAsync();
    Task SaveAsync(ProxyProfile profile);
    Task RemoveAsync();
}
