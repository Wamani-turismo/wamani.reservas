using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Travesias;

// LA GRILLA DE FECHAS. Igual que La Combi: la fecha se decide antes de vender,
// se publica, y la gente reserva sobre ella. Una salida existe aunque no haya
// nadie anotado.
public class FechasModel : TravBase
{
    public FechasModel(AppDbContext db) : base(db) { }

    [BindProperty(SupportsGet = true)] public bool Todas { get; set; }

    public void OnGet() => CargarTodo();

    public IActionResult OnPostAgregar(int travesiaId, DateTime fecha, int cupos,
                                       int cada, int veces)
    {
        if (!PuedeEditar) return RedirectToPage();
        if (cupos < 1) cupos = 20;
        if (veces < 1) veces = 1;
        if (veces > 24) veces = 24;

        var puestas = 0;
        for (var i = 0; i < veces; i++)
        {
            var dia = cada > 0 ? fecha.Date.AddDays((long)cada * i) : fecha.Date;
            // No repite una fecha que ya está cargada para esa travesía
            if (Db.TravFechas.Any(f => f.TravesiaId == travesiaId && f.Fecha == dia)) continue;
            Db.TravFechas.Add(new TravFecha { TravesiaId = travesiaId, Fecha = dia, Cupos = cupos });
            puestas++;
            if (cada <= 0) break;
        }
        Db.SaveChanges();
        Aviso = puestas == 0 ? "Esa fecha ya estaba cargada."
                             : $"Se cargaron {puestas} salida(s).";
        return RedirectToPage();
    }

    public IActionResult OnPostCupos(int id, int cupos)
    {
        if (!PuedeEditar) return RedirectToPage();
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == id);
        if (f != null && cupos >= 1) { f.Cupos = cupos; Db.SaveChanges(); }
        return RedirectToPage();
    }

    public IActionResult OnPostBorrar(int id)
    {
        if (!PuedeEditar) return RedirectToPage();
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == id);
        if (f == null) return RedirectToPage();

        // Una salida con gente anotada no se borra: primero hay que sacar la gente.
        if (Db.TravReservas.Any(r => r.FechaId == id))
        {
            Aviso = "Esa salida tiene gente anotada: no se puede borrar.";
            return RedirectToPage();
        }
        Db.TravGastos.RemoveRange(Db.TravGastos.Where(g => g.FechaId == id));
        Db.TravExtras.RemoveRange(Db.TravExtras.Where(e => e.FechaId == id));
        Db.TravLiquidaciones.RemoveRange(Db.TravLiquidaciones.Where(l => l.FechaId == id));
        Db.TravFechas.Remove(f);
        Db.SaveChanges();
        Aviso = "Salida borrada.";
        return RedirectToPage();
    }
}
