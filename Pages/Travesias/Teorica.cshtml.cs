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
        public bool PorGuia { get; set; }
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
        var reales = FilasPorSalida.TryGetValue(Fid, out var filas)
                   ? filas : new List<TravGasto>();

        // EL TEORICO SE CALCULA CON LA REGLA, NO CON LO QUE TIENE CARGADO LA SALIDA.
        //
        // Antes usaba los mismos guias que la salida, asi que esta pantalla nunca
        // podia dar diferencia: se comparaba contra si misma. Dos salidas de la
        // misma travesia con la misma gente daban teoricos distintos (una con 1
        // guia y otra con 2) y las dos informaban "sin diferencia", que es
        // exactamente el error que esta pantalla existe para encontrar.
        //
        // Ahora el teorico es lo que deberia costar: la plantilla con esta gente,
        // con los guias que manda la regla de uno cada 6 y sin nada liberado. Asi
        // la diferencia contra el real tiene nombre: un guia de mas o de menos, un
        // guia liberado, o un precio que se corrigio en la salida.
        decimal Teorico(Wamani.Reservas.Models.TravCosto c)
            => TravCalc.Total(new Wamani.Reservas.Models.TravCosto {
                   Base = c.Base, Precio = c.Precio, Cuantos = c.Cuantos,
                   Dias = c.Dias, Liberados = 0 }, Cuenta.Pax, Cuenta.GuiasRegla);

        // Se empareja POR ID del costo, no por nombre: en Iruya hay cuatro filas
        // que se llaman «Hospedaje» y emparejarlas por nombre mezcla los dias.
        var usados = new HashSet<int>();
        foreach (var g in reales.OrderBy(x => x.Orden))
        {
            var p = plantilla.FirstOrDefault(x => x.Id == g.CostoId && g.CostoId > 0)
                 ?? plantilla.FirstOrDefault(x => g.CostoId == 0 && x.Nombre == g.Nombre
                                               && !usados.Contains(x.Id));
            if (p != null) usados.Add(p.Id);
            Lineas.Add(new Linea
            {
                Nombre = g.Nombre, Grupo = g.Grupo,
                PorGuia = g.Base == BaseCosto.Guia,
                Teorico = p == null ? 0m : Teorico(p),
                Real = TravCalc.Total(g, Cuenta.Pax, Cuenta.Guias),
                Pagado = TravCalc.Pagado(g, Cuenta.Pax, Cuenta.Guias),
                Liberados = g.Liberados,
                SoloEnSalida = p == null
            });
        }
        // Lo que está en la plantilla y no se cargó en la salida
        foreach (var p in plantilla.Where(x => !usados.Contains(x.Id)))
            Lineas.Add(new Linea
            {
                Nombre = p.Nombre, Grupo = p.Grupo,
                PorGuia = p.Base == BaseCosto.Guia,
                Teorico = Teorico(p),
                Real = 0m, SoloEnPlantilla = true
            });
    }

    public decimal TotalTeorico => Lineas.Sum(l => l.Teorico);
    public decimal TotalReal => Lineas.Sum(l => l.Real);
    public decimal TotalPagado => Lineas.Sum(l => l.Pagado);
}
