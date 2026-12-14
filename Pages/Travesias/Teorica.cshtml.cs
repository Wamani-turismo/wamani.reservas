using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// TEÓRICA VS REAL de una salida: concepto por concepto, qué decía la plantilla
// y qué quedó cargado de verdad. Una diferencia casi siempre tiene nombre:
// un guía liberado, un precio que cambió o un proveedor que falta cargar.
public class TeoricaModel : TravBase
{
    public TeoricaModel(AppDbContext db) : base(db) { }

    [BindProperty(SupportsGet = true)] public int Fid { get; set; }

    public TravFecha? Salida { get; set; }
    public TravCalc.Rendicion Cuenta { get; set; } = new();

    public class Linea
    {
        public string Nombre { get; set; } = "";
        public string Grupo { get; set; } = "";
        public decimal Teorico { get; set; }
        public decimal Real { get; set; }
        public decimal Pagado { get; set; }
        public int Liberados { get; set; }
        public bool SoloEnPlantilla { get; set; }
        public bool SoloEnSalida { get; set; }
        public decimal Diferencia => Real - Teorico;
    }

    public List<Linea> Lineas { get; set; } = new();

    public void OnGet()
    {
        CargarTodo();
        if (Fid <= 0)
        {
            var hoy = DateTime.Today;
            Fid = Fechas.FirstOrDefault(f => f.Fecha.Date >= hoy)?.Id
               ?? Fechas.LastOrDefault()?.Id ?? 0;
        }
        Salida = Fechas.FirstOrDefault(f => f.Id == Fid);
        if (Salida == null) return;

        Cuenta = R(Fid);
        var plantilla = Costos.Where(c => c.TravesiaId == Salida.TravesiaId).ToList();
        var reales = Gastos.Where(g => g.FechaId == Fid).ToList();

        // El teorico va SIEMPRE sin nada liberado: asi la diferencia contra el real
        // es exactamente lo que liberaron, y se lee de una.
        decimal Teorico(Wamani.Reservas.Models.TravCosto c)
            => TravCalc.Total(new Wamani.Reservas.Models.TravCosto {
                   Base = c.Base, Precio = c.Precio, Cuantos = c.Cuantos,
                   Dias = c.Dias, Liberados = 0 }, Cuenta.Pax, Cuenta.Guias);

        foreach (var g in reales.OrderBy(x => x.Orden))
        {
            var p = plantilla.FirstOrDefault(x => x.Nombre == g.Nombre);
            Lineas.Add(new Linea
            {
                Nombre = g.Nombre, Grupo = g.Grupo,
                Teorico = p == null ? 0m : Teorico(p),
                Real = TravCalc.Total(g, Cuenta.Pax, Cuenta.Guias),
                Pagado = TravCalc.Pagado(g, Cuenta.Pax, Cuenta.Guias),
                Liberados = g.Liberados,
                SoloEnSalida = p == null
            });
        }
        // Lo que está en la plantilla y no se cargó en la salida
        foreach (var p in plantilla.Where(x => !reales.Any(g => g.Nombre == x.Nombre)))
            Lineas.Add(new Linea
            {
                Nombre = p.Nombre, Grupo = p.Grupo,
                Teorico = Teorico(p),
                Real = 0m, SoloEnPlantilla = true
            });
    }

    public decimal TotalTeorico => Lineas.Sum(l => l.Teorico);
    public decimal TotalReal => Lineas.Sum(l => l.Real);
    public decimal TotalPagado => Lineas.Sum(l => l.Pagado);
}
