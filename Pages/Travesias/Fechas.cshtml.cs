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

    // Cargar una salida nueva. Se pide lo minimo: que travesia, que dia sale y
    // cuantos cupos. La fecha de vuelta NO se carga: sale sola de los dias que
    // dura la travesia. Todo lo demas se hace despues en el operativo.
    public IActionResult OnPostAgregar(int travesiaId, DateTime fecha, int cupos)
    {
        if (!PuedeEditar) return RedirectToPage();

        var t = Db.TravTravesias.FirstOrDefault(x => x.Id == travesiaId);
        if (t == null) { Aviso = "Elegi una travesia."; return RedirectToPage(); }
        if (fecha == default) { Aviso = "Poné la fecha de salida."; return RedirectToPage(); }
        if (cupos < 1) cupos = t.Cupos > 0 ? t.Cupos : 20;

        var dia = fecha.Date;
        if (Db.TravFechas.Any(f => f.TravesiaId == travesiaId && f.Fecha == dia))
        {
            Aviso = "Esa salida ya estaba cargada.";
            return RedirectToPage();
        }

        Db.TravFechas.Add(new TravFecha
        {
            TravesiaId = travesiaId,
            Fecha = dia,
            Cupos = cupos,
            Guias = t.Guias
        });
        Db.SaveChanges();

        var hasta = dia.AddDays(Math.Max(1, t.Dias) - 1);
        Aviso = $"{t.Nombre}: sale el {dia:dd/MM/yyyy} y vuelve el {hasta:dd/MM/yyyy}.";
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
