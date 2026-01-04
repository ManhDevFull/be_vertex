using NotifyService.Models;

namespace NotifyService.Repositories;

public interface INotifyRepository
{
    Task EnsureTableAsync();
    Task<int> InsertNotificationAsync(NotificationRecord record);
    Task<IReadOnlyList<NotificationRecord>> GetPagedAsync(int skip, int take);
}
