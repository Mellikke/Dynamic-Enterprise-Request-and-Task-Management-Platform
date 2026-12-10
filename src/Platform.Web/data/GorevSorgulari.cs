using Microsoft.EntityFrameworkCore;
using Platform.Web.Models;
using Platform.Web.Models.Enums;
using Platform.Web.Models.ViewModels;

namespace Platform.Web.Data;

/// <summary>Yönetici ve çalışan ekranlarının ortak kullandığı görev sorguları.</summary>
public static class GorevSorgulari
{
    // Önce onay bekleyenler (yöneticinin yapacak işi), sonra diğer bitmemiş görevler, en sonda tamamlananlar;
    // her grubun içinde bitiş tarihi en yakın olan üstte, tarihsizler sonda.
    public static IQueryable<TaskItem> VarsayilanSira(this IQueryable<TaskItem> sorgu) =>
        sorgu.OrderBy(t => t.Status == TaskItemStatus.Completed)
             .ThenBy(t => t.Status != TaskItemStatus.AwaitingApproval)
             .ThenBy(t => t.DueDate == null)
             .ThenBy(t => t.DueDate)
             .ThenByDescending(t => t.CreatedAt);

    // Görevleri ekranda gösterilecek satırlara çevirir (tek sorgu, sadece okuma).
    public static Task<List<GorevSatiri>> SatirlaraDonusturAsync(this IQueryable<TaskItem> sorgu) =>
        sorgu.AsNoTracking()
            .Select(t => new GorevSatiri
            {
                Id = t.Id,
                Baslik = t.Title,
                Aciklama = t.Description,
                Durum = t.Status,
                Oncelik = t.Priority,
                BaslangicTarihi = t.StartDate,
                BitisTarihi = t.DueDate,
                OlusturmaTarihi = t.CreatedAt,
                TamamlanmaTarihi = t.CompletedAt,
                OlusturanAdi = t.CreatedBy!.FirstName + " " + t.CreatedBy.LastName,
                DepartmanAdi = t.Department != null ? t.Department.Name : null,
                Atananlar = t.Assignments
                    .OrderBy(a => a.Employee!.FirstName)
                    .Select(a => a.Employee!.FirstName + " " + a.Employee.LastName)
                    .ToList(),
                Kisiler = t.Assignments
                    .OrderBy(a => a.Employee!.FirstName)
                    .Select(a => new AtamaSatiri
                    {
                        CalisanId = a.EmployeeId,
                        AdSoyad = a.Employee!.FirstName + " " + a.Employee.LastName,
                        Pay = a.Note,
                        Durum = a.Status,
                        BitirmeZamani = a.CompletedAt
                    })
                    .ToList()
            })
            .ToListAsync();

    /// <summary>
    /// Görevin durumunu kişilerin durumlarından yeniden hesaplar (Assignments yüklenmiş olmalı).
    /// Herkes payını bitirdiyse: Onay Bekliyor. Biri başladıysa ya da bitirdiyse: Devam Ediyor. Hiç kimse başlamadıysa: Bekliyor.
    /// Yönetici onayıyla verilen "Tamamlandı" durumuna dokunulmaz.
    /// </summary>
    public static void DurumuKisilerdenGuncelle(TaskItem gorev)
    {
        if (gorev.Status == TaskItemStatus.Completed || gorev.Assignments.Count == 0)
        {
            return;
        }

        if (gorev.Assignments.All(a => a.Status == TaskItemStatus.Completed))
        {
            gorev.Status = TaskItemStatus.AwaitingApproval;
        }
        else if (gorev.Assignments.Any(a => a.Status != TaskItemStatus.Pending))
        {
            gorev.Status = TaskItemStatus.InProgress;
        }
        else
        {
            gorev.Status = TaskItemStatus.Pending;
        }

        gorev.CompletedAt = null;
    }
}
