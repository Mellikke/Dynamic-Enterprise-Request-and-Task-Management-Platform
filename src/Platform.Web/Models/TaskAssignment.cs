using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Platform.Web.Models.Enums;

namespace Platform.Web.Models;

/// <summary>Bir görevin bir çalışana atanması. Bir görev birden fazla kişiye atanabilir.</summary>
public class TaskAssignment
{
    public int Id { get; set; }

    public int TaskId { get; set; }

    [ForeignKey(nameof(TaskId))]
    public TaskItem? TaskItem { get; set; }

    public int EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    // Görev kişilere bölündüyse bu kişinin payı ("sen şunu yap"). Boşsa kişi görevin tamamından sorumludur.
    [MaxLength(1000)]
    public string? Note { get; set; }

    // Bu kişinin kendi payındaki durumu: Pending (başlamadı), InProgress (çalışıyor), Completed (payını bitirdi).
    // Herkes payını bitirince görev "Onay Bekliyor" olur; görevin "Tamamlandı" olması yönetici onayıyla olur.
    public TaskItemStatus Status { get; set; } = TaskItemStatus.Pending;

    // Kişi payını bitirdiğinde doldurulur.
    public DateTime? CompletedAt { get; set; }
}
