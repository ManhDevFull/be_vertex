using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using be_dotnet_ecommerce1.Data;
using dotnet.Dtos.admin;
using dotnet.Options;
using dotnet.Repository.IRepository;
using dotnet.Service.IService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace dotnet.Service
{
  public class AdminDashboardService : IAdminDashboardService
  {
    // TrendDays drives the chart length; ChangeWindowDays is used for % deltas.
    private const int TrendDays = 14;
    private const int ChangeWindowDays = 7;

    private readonly IOrderRepository _orderRepository;
    private readonly IReviewRepository _reviewRepository;
    private readonly ConnectData _connect;
    private readonly IDatabase _cache;
    private readonly RedisOptions _options;
    private readonly ILogger<AdminDashboardService> _logger;

    private static readonly JsonSerializerOptions CacheSerializerOptions = new()
    {
      PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AdminDashboardService(
      IOrderRepository orderRepository,
      IReviewRepository reviewRepository,
      ConnectData connect,
      IConnectionMultiplexer redis,
      IOptions<RedisOptions> options,
      ILogger<AdminDashboardService> logger)
    {
      _orderRepository = orderRepository;
      _reviewRepository = reviewRepository;
      _connect = connect;
      _cache = redis.GetDatabase();
      _options = options.Value;
      _logger = logger;
    }

    public async Task<AdminDashboardSummaryDTO> GetSummaryAsync(
      CancellationToken cancellationToken = default)
    {
      var cacheKey = _options.DashboardSummaryKey;
      if (!string.IsNullOrWhiteSpace(cacheKey))
      {
        // Redis-first read to avoid repeated DB hits for dashboard metrics.
        var cached = await TryGetCachedSummaryAsync(cacheKey);
        if (cached != null)
        {
          return cached;
        }
      }

      var summary = await BuildSummaryAsync(cancellationToken);

      if (!string.IsNullOrWhiteSpace(cacheKey))
      {
        await TrySetCachedSummaryAsync(cacheKey, summary);
      }

      return summary;
    }

    public async Task InvalidateSummaryAsync(CancellationToken cancellationToken = default)
    {
      var cacheKey = _options.DashboardSummaryKey;
      if (string.IsNullOrWhiteSpace(cacheKey))
      {
        return;
      }

      try
      {
        // Best-effort cache invalidation for fresh dashboard data.
        await _cache.KeyDeleteAsync(cacheKey);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to invalidate dashboard summary cache.");
      }
    }

    private async Task<AdminDashboardSummaryDTO> BuildSummaryAsync(
      CancellationToken cancellationToken)
    {
      var orderSummary = await _orderRepository.GetSummaryAsync();
      var reviewSummary = await _reviewRepository.GetSummaryAsync();

      var totalCustomers = await _connect.accounts
        .AsNoTracking()
        .CountAsync(a => a.role != 0, cancellationToken);

      var totalProducts = await _connect.products
        .AsNoTracking()
        .CountAsync(p => !p.isdeleted, cancellationToken);

      var recentOrders = await LoadRecentOrdersAsync(6, cancellationToken);
      var trendResult = await BuildTrendAsync(cancellationToken);

      return new AdminDashboardSummaryDTO
      {
        OrderSummary = orderSummary,
        ReviewSummary = reviewSummary,
        TotalCustomers = totalCustomers,
        TotalProducts = totalProducts,
        RecentOrders = recentOrders,
        Trend = trendResult.Points,
        Changes = trendResult.Changes,
        GeneratedAt = DateTime.UtcNow
      };
    }

    private sealed class TrendBucket
    {
      public DateTime Date { get; set; }
      public long Revenue { get; set; }
      public long Cost { get; set; }
      public long Profit { get; set; }
      public int Orders { get; set; }
    }

    private sealed class TrendResult
    {
      public List<AdminDashboardTrendPointDTO> Points { get; init; } = new();
      public AdminDashboardChangeDTO Changes { get; init; } = new();
    }

    private async Task<TrendResult> BuildTrendAsync(
      CancellationToken cancellationToken)
    {
      var endDate = DateTime.UtcNow.Date;
      var startDate = endDate.AddDays(-(TrendDays - 1));

      // Pull delivered order line items for revenue/cost/profit.
      var deliveredLines = await _connect.orderdetails
        .AsNoTracking()
        .Include(od => od.order)
        .Include(od => od.variant)
        .Where(od => od.order != null
          && od.order.orderdate >= startDate
          && od.order.statusorder == "DELIVERED")
        .Select(od => new
        {
          Date = od.order!.orderdate.Date,
          Quantity = od.quantity,
          Price = od.variant != null ? od.variant.price : 0,
          Cost = od.variant != null ? od.variant.inputprice : 0
        })
        .ToListAsync(cancellationToken);

      var revenueLookup = deliveredLines
        .GroupBy(line => line.Date)
        .ToDictionary(
          g => g.Key,
          g => g.Sum(line => (long)line.Quantity * line.Price));

      var costLookup = deliveredLines
        .GroupBy(line => line.Date)
        .ToDictionary(
          g => g.Key,
          g => g.Sum(line => (long)line.Quantity * line.Cost));

      // Orders per day (all statuses) for the activity trend.
      var orderCounts = await _connect.orders
        .AsNoTracking()
        .Where(o => o.orderdate >= startDate)
        .GroupBy(o => o.orderdate.Date)
        .Select(g => new { Date = g.Key, Count = g.Count() })
        .ToListAsync(cancellationToken);

      var orderLookup = orderCounts.ToDictionary(k => k.Date, v => v.Count);

      var buckets = new List<TrendBucket>(TrendDays);
      for (var i = 0; i < TrendDays; i++)
      {
        var day = startDate.AddDays(i);
        revenueLookup.TryGetValue(day, out var revenue);
        costLookup.TryGetValue(day, out var cost);
        orderLookup.TryGetValue(day, out var orders);

        buckets.Add(new TrendBucket
        {
          Date = day,
          Revenue = revenue,
          Cost = cost,
          Profit = revenue - cost,
          Orders = orders
        });
      }

      var currentStart = endDate.AddDays(-(ChangeWindowDays - 1));
      var previousStart = currentStart.AddDays(-ChangeWindowDays);

      var currentRange = buckets
        .Where(b => b.Date >= currentStart && b.Date <= endDate)
        .ToList();
      var previousRange = buckets
        .Where(b => b.Date >= previousStart && b.Date < currentStart)
        .ToList();

      var currentRevenue = currentRange.Sum(b => b.Revenue);
      var previousRevenue = previousRange.Sum(b => b.Revenue);
      var currentProfit = currentRange.Sum(b => b.Profit);
      var previousProfit = previousRange.Sum(b => b.Profit);
      var currentOrders = currentRange.Sum(b => (long)b.Orders);
      var previousOrders = previousRange.Sum(b => (long)b.Orders);

      var changes = new AdminDashboardChangeDTO
      {
        RevenuePercent = CalculateChangePercent(currentRevenue, previousRevenue),
        ProfitPercent = CalculateChangePercent(currentProfit, previousProfit),
        OrderPercent = CalculateChangePercent(currentOrders, previousOrders)
      };

      var points = buckets
        .Select(b => new AdminDashboardTrendPointDTO
        {
          Date = b.Date.ToString("yyyy-MM-dd"),
          Revenue = b.Revenue,
          Cost = b.Cost,
          Profit = b.Profit,
          Orders = b.Orders
        })
        .ToList();

      return new TrendResult
      {
        Points = points,
        Changes = changes
      };
    }

    private static double CalculateChangePercent(long current, long previous)
    {
      if (previous == 0)
      {
        if (current == 0)
        {
          return 0;
        }
        return 100 * Math.Sign(current);
      }

      return ((current - previous) / (double)Math.Abs(previous)) * 100;
    }

    private async Task<List<AdminDashboardOrderDTO>> LoadRecentOrdersAsync(
      int limit,
      CancellationToken cancellationToken)
    {
      return await _connect.orders
        .AsNoTracking()
        .OrderByDescending(o => o.orderdate)
        .Take(limit)
        .Select(o => new AdminDashboardOrderDTO
        {
          Id = o.id,
          CustomerName = ((o.account != null
              ? (o.account.firstname ?? string.Empty) + " " + (o.account.lastname ?? string.Empty)
              : string.Empty)).Trim(),
          CustomerEmail = o.account != null ? (o.account.email ?? string.Empty) : string.Empty,
          ItemCount = o.orderdetails.Sum(od => (int?)od.quantity) ?? 0,
          TotalPrice = o.orderdetails
            .Select(od => (long?)od.quantity * (od.variant != null ? od.variant.price : 0))
            .Sum() ?? 0,
          StatusOrder = o.statusorder ?? string.Empty,
          StatusPay = o.statuspay ?? string.Empty,
          TypePay = o.typepay ?? string.Empty,
          OrderDate = o.orderdate
        })
        .ToListAsync(cancellationToken);
    }

    private async Task<AdminDashboardSummaryDTO?> TryGetCachedSummaryAsync(string cacheKey)
    {
      try
      {
        var cached = await _cache.StringGetAsync(cacheKey);
        if (!cached.HasValue)
        {
          return null;
        }

        return JsonSerializer.Deserialize<AdminDashboardSummaryDTO>(
          cached!, CacheSerializerOptions);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to read dashboard summary cache.");
        return null;
      }
    }

    private async Task TrySetCachedSummaryAsync(string cacheKey, AdminDashboardSummaryDTO summary)
    {
      try
      {
        var ttlSeconds = _options.DashboardSummaryTtlSeconds;
        if (ttlSeconds <= 0)
        {
          ttlSeconds = 60;
        }

        var payload = JsonSerializer.Serialize(summary, CacheSerializerOptions);
        await _cache.StringSetAsync(cacheKey, payload, TimeSpan.FromSeconds(ttlSeconds));
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to write dashboard summary cache.");
      }
    }
  }
}
