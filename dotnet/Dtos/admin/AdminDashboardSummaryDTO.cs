using System;
using System.Collections.Generic;

namespace dotnet.Dtos.admin
{
  public class AdminDashboardSummaryDTO
  {
    public OrderAdminSummaryDTO OrderSummary { get; set; } = new();
    public ReviewAdminSummaryDTO ReviewSummary { get; set; } = new();
    public int TotalCustomers { get; set; }
    public int TotalProducts { get; set; }
    public List<AdminDashboardOrderDTO> RecentOrders { get; set; } = new();
    public AdminDashboardChangeDTO Changes { get; set; } = new();
    public List<AdminDashboardTrendPointDTO> Trend { get; set; } = new();
    public DateTime GeneratedAt { get; set; }
  }

  public class AdminDashboardChangeDTO
  {
    public double RevenuePercent { get; set; }
    public double ProfitPercent { get; set; }
    public double OrderPercent { get; set; }
  }

  public class AdminDashboardTrendPointDTO
  {
    public string Date { get; set; } = string.Empty;
    public long Revenue { get; set; }
    public long Cost { get; set; }
    public long Profit { get; set; }
    public int Orders { get; set; }
  }

  public class AdminDashboardOrderDTO
  {
    public int Id { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public int ItemCount { get; set; }
    public long TotalPrice { get; set; }
    public string StatusOrder { get; set; } = string.Empty;
    public string StatusPay { get; set; } = string.Empty;
    public string TypePay { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
  }
}
