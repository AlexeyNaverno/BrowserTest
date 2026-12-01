using OnlyProxyBrowser.Core.Models;

namespace OnlyProxyBrowser.Core.Networking;

public interface IBrowserProxyConfigurator
{
    Task ApplyAsync(Uri localProxyUri, CancellationToken cancellationToken = default);
}

public enum ProxySessionFailure
{
    BridgeStart,
    UpstreamRejected,
    PlatformConfiguration
}

/// <summary>
/// Runs the bridge and applies platform routing before the app is allowed to create a browser view.
/// </summary>
public sealed class BrowserSessionService
{
    private readonly ProxyBridge _bridge;
    private readonly ProxyTunnelProbe _probe;
    private readonly IBrowserProxyConfigurator _configurator;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    public BrowserSessionService(ProxyBridge bridge, ProxyTunnelProbe probe, IBrowserProxyConfigurator configurator)
    {
        _bridge = bridge;
        _probe = probe;
        _configurator = configurator;
    }

    public ProxyProfile? ActiveProfile { get; private set; }
    public Uri? LocalProxyUri => ActiveProfile is null ? null : _bridge.LocalProxyUri;
    public bool IsReady => ActiveProfile is not null && _bridge.IsRunning && LocalProxyUri is not null;

    public async Task StartAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsReady)
                throw new ProxySessionStartException(ProxySessionFailure.PlatformConfiguration);

            try
            {
                await _bridge.StartAsync(profile, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw new ProxySessionStartException(ProxySessionFailure.BridgeStart);
            }

            try
            {
                var localUri = _bridge.LocalProxyUri ?? throw new ProxyTunnelProbeException();
                await _probe.VerifyAsync(localUri, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw new ProxySessionStartException(ProxySessionFailure.UpstreamRejected);
            }

            try
            {
                await _configurator.ApplyAsync(_bridge.LocalProxyUri!, cancellationToken).ConfigureAwait(false);
                ActiveProfile = profile;
            }
            catch (OperationCanceledException)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception)
            {
                await _bridge.StopAsync().ConfigureAwait(false);
                throw new ProxySessionStartException(ProxySessionFailure.PlatformConfiguration);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Stops the bridge but deliberately does not clear the browser's proxy override. A dead
    /// loopback proxy must make requests fail, not cause a direct route to be selected.
    /// </summary>
    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ActiveProfile = null;
            await _bridge.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }
}

public sealed class ProxySessionStartException : Exception
{
    public ProxySessionStartException(ProxySessionFailure failure)
        : base(failure switch
        {
            ProxySessionFailure.BridgeStart => "Не удалось запустить локальный proxy bridge.",
            ProxySessionFailure.UpstreamRejected => "Прокси не прошёл проверку. Проверьте тип, адрес, порт и учётные данные.",
            _ => "Не удалось безопасно применить прокси на этом устройстве. Просмотр заблокирован."
        })
    {
        Failure = failure;
    }

    public ProxySessionFailure Failure { get; }
}
