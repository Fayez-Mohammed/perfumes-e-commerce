using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

public class ProductViewTracker
{
    private readonly ConcurrentDictionary<int, HashSet<string>> _views = new();
    private readonly ConcurrentDictionary<string, int> _connections = new();
    private readonly object _sync = new();

    public (int? PreviousProductId, int PreviousCount, int CurrentCount) AddViewer(int productId, string connectionId)
    {
        lock (_sync)
        {
            int? previousProductId = null;
            int previousCount = 0;

            if (_connections.TryGetValue(connectionId, out var existingProductId) && existingProductId != productId)
            {
                previousProductId = existingProductId;
                previousCount = RemoveConnectionFromProductLocked(existingProductId, connectionId);
            }

            var viewers = _views.GetOrAdd(productId, _ => new HashSet<string>());
            viewers.Add(connectionId);
            _connections[connectionId] = productId;

            return (previousProductId, previousCount, viewers.Count);
        }
    }

    public (int ProductId, int Count)? RemoveViewer(string connectionId)
    {
        lock (_sync)
        {
            if (!_connections.TryRemove(connectionId, out var productId))
                return null;

            var count = RemoveConnectionFromProductLocked(productId, connectionId);
            return (productId, count);
        }
    }

    public int GetViewers(int productId)
    {
        lock (_sync)
        {
            return _views.TryGetValue(productId, out var viewers)
                ? viewers.Count
                : 0;
        }
    }

    private int RemoveConnectionFromProductLocked(int productId, string connectionId)
    {
        if (!_views.TryGetValue(productId, out var viewers))
            return 0;

        viewers.Remove(connectionId);
        var count = viewers.Count;
        if (count == 0)
            _views.TryRemove(productId, out _);

        return count;
    }
}

public class ProductViewHub : Hub
{
    private readonly ProductViewTracker _tracker;

    public ProductViewHub(ProductViewTracker tracker)
    {
        _tracker = tracker;
    }

    public async Task JoinProduct(int productId)
    {
        var (previousProductId, previousCount, currentCount) = _tracker.AddViewer(productId, Context.ConnectionId);

        if (previousProductId.HasValue)
        {
            var previousGroup = $"product-{previousProductId.Value}";
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, previousGroup);
            await Clients.Group(previousGroup).SendAsync("ViewersUpdated", previousCount);
        }

        var currentGroup = $"product-{productId}";
        await Groups.AddToGroupAsync(Context.ConnectionId, currentGroup);
        await Clients.Group(currentGroup).SendAsync("ViewersUpdated", currentCount);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var removed = _tracker.RemoveViewer(Context.ConnectionId);
        if (removed.HasValue)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"product-{removed.Value.ProductId}");
            await Clients.Group($"product-{removed.Value.ProductId}")
                .SendAsync("ViewersUpdated", removed.Value.Count);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
