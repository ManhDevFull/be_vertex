using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using dotnet.Dtos;
using dotnet.Dtos.admin;
using dotnet.Dtos.track_order;
using dotnet.Model;
using dotnet.Repository.IRepository;
using dotnet.Service.IService;

namespace dotnet.Service
{
  public class OrderService : IOrderService
  {
    private readonly IOrderRepository _repo;
    private readonly IOrderNotificationPublisher _notificationPublisher;
    private readonly IAdminDashboardService _dashboardService;
    public OrderService(
      IOrderRepository repo,
      IOrderNotificationPublisher notificationPublisher,
      IAdminDashboardService dashboardService)
    {
      _repo = repo;
      _notificationPublisher = notificationPublisher;
      _dashboardService = dashboardService;
    }

    public async Task<IEnumerable<OrderHistoryDTO>> GetOrderHistoryAsync(int accountId)
    {
      return await _repo.GetOrderHistoryAsync(accountId);
    }

    public Task<PagedResult<Order>> GetOrdersAsync(
        int page,
        int size,
        string? status,
        string? payment,
        string? payType,
        string? keyword,
        DateTime? fromDate,
        DateTime? toDate)
    {
      return _repo.GetOrdersAsync(page, size, status, payment, payType, keyword, fromDate, toDate);
    }

    public Task<Order?> GetOrderDetailAsync(int orderId)
    {
      return _repo.GetOrderDetailAsync(orderId);
    }

    public Task<bool> UpdateOrderStatusAsync(int orderId, string status, string? paymentStatus)
    {
      return UpdateStatusAndRefreshAsync(orderId, status, paymentStatus);
    }

    public Task<OrderAdminSummaryDTO> GetSummaryAsync()
    {
      return _repo.GetSummaryAsync();
    }

    public Task<CreateOrderResponseDto> CreateOrdersFromCartAsync(
      int accountId,
      CreateOrderRequestDto request,
      CancellationToken cancellationToken = default)
    {
      return CreateAndNotifyAsync(accountId, request, cancellationToken);
    }

    private async Task<CreateOrderResponseDto> CreateAndNotifyAsync(
      int accountId,
      CreateOrderRequestDto request,
      CancellationToken cancellationToken)
    {
      var result = await _repo.CreateOrdersFromCartAsync(accountId, request, cancellationToken);
      await _notificationPublisher.PublishOrderCreatedAsync(result, cancellationToken);
      await _dashboardService.InvalidateSummaryAsync(cancellationToken);
      return result;
    }

    private async Task<bool> UpdateStatusAndRefreshAsync(
      int orderId,
      string status,
      string? paymentStatus)
    {
      var updated = await _repo.UpdateOrderStatusAsync(orderId, status, paymentStatus);
      if (updated)
      {
        // Invalidate cached dashboard metrics after admin status changes.
        await _dashboardService.InvalidateSummaryAsync();
      }
      return updated;
    }

    public async Task<ICollection<TrackOrderDTO>> getTrackOrder(int id)
    {
      var rs = await _repo.getTrackOrder(id);
      return rs;
    }

    public Task<TimeLineDTO?> getTimeLineByIdOrder(int idOrder)
    {
      var rs = _repo.getTimeLineByIdOrder(idOrder);
      return rs;
    }

  }
}
