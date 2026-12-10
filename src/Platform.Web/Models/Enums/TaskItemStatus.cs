namespace Platform.Web.Models.Enums;

/// <summary>Bir görevin durumu.</summary>
public enum TaskItemStatus
{
    Pending = 0,     // Bekliyor
    InProgress = 1,  // Devam ediyor
    Completed = 2,   // Tamamlandı — sadece yönetici onayıyla verilir
    AwaitingApproval = 3 // Onay bekliyor — çalışan "tamamladım" dedi, yönetici onayı bekleniyor
}
