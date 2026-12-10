using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Platform.Web.Data;
using Platform.Web.Models.Enums;
using Platform.Web.Models.ViewModels;

namespace Platform.Web.Controllers;

// Çalışan sadece kendisine atanmış görevleri görür ve onların durumunu günceller.
[Authorize(Roles = "Calisan")]
public class CalisanController : Controller
{
    private readonly AppDbContext _db;

    public CalisanController(AppDbContext db)
    {
        _db = db;
    }

    private int MevcutKullaniciId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // ---------------- Görevlerim ----------------

    [HttpGet]
    public async Task<IActionResult> Index(TaskItemStatus? durum)
    {
        var calisanId = MevcutKullaniciId;
        var bugun = DateTime.Today;

        var gorevlerim = _db.Tasks
            .AsNoTracking()
            .Where(t => t.Assignments.Any(a => a.EmployeeId == calisanId));

        var liste = durum.HasValue ? gorevlerim.Where(t => t.Status == durum.Value) : gorevlerim;

        var model = new CalisanGorevlerimViewModel
        {
            CalisanId = calisanId,
            Bekleyen = await gorevlerim.CountAsync(t => t.Status == TaskItemStatus.Pending),
            DevamEden = await gorevlerim.CountAsync(t => t.Status == TaskItemStatus.InProgress),
            OnayBekleyen = await gorevlerim.CountAsync(t => t.Status == TaskItemStatus.AwaitingApproval),
            Tamamlanan = await gorevlerim.CountAsync(t => t.Status == TaskItemStatus.Completed),
            Geciken = await gorevlerim.CountAsync(t =>
                t.Status != TaskItemStatus.Completed && t.Status != TaskItemStatus.AwaitingApproval
                && t.DueDate != null && t.DueDate < bugun),
            DurumFiltresi = durum,
            Gorevler = await liste.VarsayilanSira().SatirlaraDonusturAsync()
        };

        return View(model);
    }

    // ---------------- Görev detayı ----------------
    // Çalışan sadece kendisine atanmış görevin detayını görebilir; başkasının görevi için 404 döner.

    [HttpGet]
    public async Task<IActionResult> GorevDetay([FromRoute] int id)
    {
        var calisanId = MevcutKullaniciId;

        var gorev = (await _db.Tasks
            .Where(t => t.Id == id && t.Assignments.Any(a => a.EmployeeId == calisanId))
            .SatirlaraDonusturAsync())
            .FirstOrDefault();

        if (gorev is null)
        {
            return NotFound();
        }

        ViewData["CalisanId"] = calisanId;
        return View(gorev);
    }

    // ---------------- Durum güncelleme ----------------
    // Çalışan sadece KENDİ payının durumunu değiştirir (TaskAssignment.Status):
    //   Başla            -> InProgress (Çalışıyor)
    //   Payımı bitirdim  -> Completed  (Bitirdi)
    //   Geri al          -> InProgress
    // Görevin durumu kişilerden hesaplanır: herkes bitirince görev "Onay Bekliyor" olur ve yöneticiye gider.
    // "Tamamlandı" sadece yönetici onayıyla verilir; onaylanmış görev çalışan tarafından değiştirilemez.

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DurumGuncelle([FromRoute] int id, TaskItemStatus durum, string? donus = null)
    {
        if (durum != TaskItemStatus.InProgress && durum != TaskItemStatus.Completed)
        {
            return BadRequest();
        }

        var calisanId = MevcutKullaniciId;

        // Görev bu çalışana atanmamışsa bulunamaz; başkasının görevi değiştirilemez.
        var gorev = await _db.Tasks
            .Include(t => t.Assignments)
            .FirstOrDefaultAsync(t => t.Id == id && t.Assignments.Any(a => a.EmployeeId == calisanId));

        if (gorev is null)
        {
            return NotFound();
        }

        if (gorev.Status == TaskItemStatus.Completed)
        {
            TempData["Hata"] = $"\"{gorev.Title}\" görevi yöneticiniz tarafından onaylanmış; durumu değiştirilemez.";
            return Geri(id, donus);
        }

        var payim = gorev.Assignments.First(a => a.EmployeeId == calisanId);

        if (payim.Status != durum)
        {
            payim.Status = durum;
            payim.CompletedAt = durum == TaskItemStatus.Completed ? DateTime.UtcNow : null;

            var oncekiGorevDurumu = gorev.Status;
            GorevSorgulari.DurumuKisilerdenGuncelle(gorev);
            await _db.SaveChangesAsync();

            if (durum == TaskItemStatus.Completed)
            {
                var kalan = gorev.Assignments.Count(a => a.Status != TaskItemStatus.Completed);
                TempData["Basari"] = kalan == 0
                    ? $"\"{gorev.Title}\" görevinde herkes payını bitirdi; görev yöneticinizin onayına gönderildi."
                    : $"\"{gorev.Title}\" görevindeki payınızı bitirdiniz. {kalan} kişi daha bitirince görev yöneticinin onayına gidecek.";
            }
            else
            {
                TempData["Basari"] = oncekiGorevDurumu == TaskItemStatus.AwaitingApproval
                    ? $"\"{gorev.Title}\" görevi onaydan geri çekildi; payınız tekrar \"Çalışıyor\"."
                    : $"\"{gorev.Title}\" görevindeki payınız \"Çalışıyor\" olarak güncellendi.";
            }
        }

        return Geri(id, donus);
    }

    // İşlem detay sayfasından yapıldıysa detay sayfasına, değilse listeye dönülür.
    private IActionResult Geri(int id, string? donus) =>
        donus == "detay"
            ? RedirectToAction(nameof(GorevDetay), new { id })
            : RedirectToAction(nameof(Index));
}
