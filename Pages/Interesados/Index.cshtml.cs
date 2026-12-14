using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Interesados;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public List<Interesado> Lista { get; set; } = new();

    // Grupos de 2 o más que coinciden en región y fechas (lo mismo que avisa la campanita)
    public List<Wamani.Reservas.Services.GrupoUnion> Grupos { get; set; } = new();

    // Salidas ya cargadas a las que se les puede sumar alguno de estos interesados
    public List<Wamani.Reservas.Services.SalidaParaSumar> Salidas { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? Aviso { get; set; }

    public async Task OnGetAsync()
    {
        Lista = await _db.Interesados
            .OrderBy(i => i.FechaDesde)
            .ThenBy(i => i.Id)
            .ToListAsync();

        var hoy = Wamani.Reservas.Services.Reloj.HoyJujuy();
        Grupos = Wamani.Reservas.Services.Uniones.PorRegion(Lista, hoy);
        Salidas = Wamani.Reservas.Services.Uniones.ConSalidas(
            Lista,
            await _db.Reservas.ToListAsync(),
            await _db.Excursiones.ToListAsync(),
            hoy);
    }

    public async Task<IActionResult> OnPostEliminarAsync(int id)
    {
        var i = await _db.Interesados.FindAsync(id);
        if (i is not null)
        {
            _db.Interesados.Remove(i);
            await _db.SaveChangesAsync();
        }
        return RedirectToPage("/Interesados/Index", new { Aviso = "Interesado eliminado." });
    }
}
