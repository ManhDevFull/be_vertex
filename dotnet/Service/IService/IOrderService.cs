using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using dotnet.Dtos;
using dotnet.Dtos.admin;
using dotnet.Dtos.track_order;
using dotnet.Model;

namespace dotnet.Service.IService
{
  public interface IOrderService
  {
    Task <ICollection<TrackOrderDTO>> getTrackOrder(int id);
    Task<TimeLineDTO?> getTimeLineByIdOrder(int idOrder);
    Task<IEnumerable<OrderHistoryDTO>> GetOrderHistoryAsync(int accountId);

    Task<PagedResult<Order>> GetOrdersAsync(
      int page,
      int size,
      string? status,
      string? payment,
      string? payType,
      string? keyword,
      DateTime? fromDate,
      DateTime? toDate);

    Task<Order?> GetOrderDetailAsync(int orderId);
    Task<bool> UpdateOrderStatusAsync(int orderId, string status, string? paymentStatus);
    Task<OrderAdminSummaryDTO> GetSummaryAsync();
    Task<CreateOrderResponseDto> CreateOrdersFromCartAsync(
      int accountId,
      CreateOrderRequestDto request,
      CancellationToken cancellationToken = default);
  }
}
