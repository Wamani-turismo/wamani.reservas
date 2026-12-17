using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Travesias;

// GASTOS E INGRESOS EXTRA de las travesías: lo que no sale de la plantilla.
// La pauta de una salida, una propina, una venta suelta.
public class ExtrasModel : TravBase
{
    public ExtrasModel(AppDbContext db) : base(db) { }
    public void OnGet() => CargarTodo();

    public IActionResult OnPostAgregar(string tipo, string concepto, decimal monto,
                                       DateTime fecha, int? fechaId, string quien, string reparto)
    {
        if (!PuedeEditar) return RedirectToPage();
        if (string.IsNullOrWhiteSpace(concepto) || monto == 0) return RedirectToPage();

        Db.TravExtras.Add(new TravExtra
        {
            FechaId  = fechaId is > 0 ? fechaId : null,
            Tipo     = tipo == "Ingreso" ? "Ingreso" : "Gasto",
            Concepto = concepto.Trim(),
            Monto    = Math.Abs(monto),
            Fecha    = fecha == default ? DateTime.Today : fecha.Date,
            Quien    = Socio.Valido(quien),
            Reparto  = reparto == "1",
            QuienToco = QuienSoy,
            TocadoEl  = Wamani.Reservas.Services.Reloj.AhoraJujuy()
        });
        Db.SaveChanges();
        Aviso = "Anotado.";
        return RedirectToPage();
    }

    public IActionResult OnPostBorrar(int id)
    {
        if (!PuedeEditar) return RedirectToPage();
        var e = Db.TravExtras.FirstOrDefault(x => x.Id == id);
        if (e != null) { Db.TravExtras.Remove(e); Db.SaveChanges(); Aviso = "Borrado."; }
        return RedirectToPage();
    }
}
