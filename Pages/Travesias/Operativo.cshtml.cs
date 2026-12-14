using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// EL OPERATIVO DE UNA SALIDA. La pantalla donde se trabaja todos los días.
//
// Arriba la gente anotada, con quién la cobró. Abajo los gastos, con el tilde
// de liberado por guía y quién paga cada uno. Al pie, la rendición: cuánto
// puso cada uno y quién le tiene que pasar plata a quién.
public class OperativoModel : TravBase
{
    public OperativoModel(AppDbContext db) : base(db) { }

    [BindProperty(SupportsGet = true)] public int Fid { get; set; }

    public TravFecha? Salida { get; set; }
    public TravTravesia Travesia { get; set; } = new();
    public List<TravGasto> Filas { get; set; } = new();
    public List<TravReserva> Anotados { get; set; } = new();
    public TravCalc.Rendicion Cuenta { get; set; } = new();

    public void OnGet()
    {
        // Si no vino salida, abre la primera que viene
        if (Fid <= 0)
        {
            var hoy = DateTime.Today;
            var prox = Db.TravFechas.Where(f => f.Fecha >= hoy).OrderBy(f => f.Fecha).FirstOrDefault()
                    ?? Db.TravFechas.OrderByDescending(f => f.Fecha).FirstOrDefault();
            Fid = prox?.Id ?? 0;
        }
        if (Fid > 0) AsegurarOperativo(Fid);

        CargarTodo();
        Salida = Fechas.FirstOrDefault(f => f.Id == Fid);
        if (Salida == null) return;
        Travesia = Trav(Salida.TravesiaId);
        Filas = Gastos.Where(g => g.FechaId == Fid).OrderBy(g => g.Orden).ThenBy(g => g.Id).ToList();
        Anotados = Reservas.Where(r => r.FechaId == Fid).OrderBy(r => r.Id).ToList();
        Cuenta = R(Fid);
    }

    public List<TravPago> PagosDe(int reservaId) => Pagos.Where(p => p.ReservaId == reservaId).ToList();
    public decimal CobradoDe(int reservaId) => PagosDe(reservaId).Sum(p => p.Monto);

    public decimal TotalFila(TravGasto g) => TravCalc.Total(g, Cuenta.Pax, Cuenta.Guias);
    public int CantFila(TravGasto g) => TravCalc.Cantidad(g, Cuenta.Pax, Cuenta.Guias);
    public decimal PagadoFila(TravGasto g) => TravCalc.Pagado(g, Cuenta.Pax, Cuenta.Guias);

    // Lo que dice la plantilla hoy, para comparar con lo cargado
    public decimal Teorico => Cuenta.Teorico;

    // ---------- GUARDAR EL OPERATIVO ----------
    //
    // Las listas llegan emparejadas por posición: cada fila aporta exactamente un
    // valor a cada lista. Los tildes van por un campo oculto que siempre manda
    // valor (un checkbox sin marcar no manda nada y correría todo un lugar).
    public IActionResult OnPostGuardar(int fid, int guias, List<int> gid, List<decimal> precio,
        List<int> cuantos, List<int> dias, List<int> liberados,
        List<string> paga, List<string> fuera, List<decimal> sena, List<decimal> saldo,
        List<string> fsena, List<string> fsaldo, List<string> pagado, List<string> nota)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });

        var n = gid.Count;
        if (precio.Count != n || cuantos.Count != n || dias.Count != n ||
            liberados.Count != n || paga.Count != n || fuera.Count != n ||
            sena.Count != n || saldo.Count != n || pagado.Count != n)
        {
            Aviso = "No se guardó nada: el formulario llegó incompleto.";
            return RedirectToPage(new { fid });
        }

        // Cuantos guias van en esta salida: de aca salen todas las filas "Por guía".
        var laFecha = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (laFecha != null) laFecha.Guias = Math.Max(0, guias);

        var enBase = Db.TravGastos.Where(g => g.FechaId == fid).ToList();
        for (var i = 0; i < n; i++)
        {
            var g = enBase.FirstOrDefault(x => x.Id == gid[i]);
            if (g == null) continue;
            g.Precio          = precio[i];
            g.Cuantos         = Math.Max(0, cuantos[i]);
            g.Dias            = Math.Max(1, dias[i]);
            g.Liberados       = g.Base == BaseCosto.Guia
                                ? Math.Max(0, liberados[i]) : 0;
            g.Paga            = Socio.Valido(paga.ElementAtOrDefault(i));
            g.FueraDelReparto = Si(fuera, i);
            g.Sena            = sena[i];
            g.Saldo           = saldo[i];
            g.FechaSena       = Dia(fsena.ElementAtOrDefault(i));
            g.FechaSaldo      = Dia(fsaldo.ElementAtOrDefault(i));
            g.Pagado          = Si(pagado, i);
            g.Nota            = string.IsNullOrWhiteSpace(nota.ElementAtOrDefault(i))
                                ? null : nota[i]!.Trim();
        }
        Db.SaveChanges();
        Aviso = "Operativo guardado.";
        return RedirectToPage(new { fid });
    }

    // ---------- LA GENTE ----------
    public IActionResult OnPostAnotar(int fid, string titular, int pax,
                                      decimal precioPP, string quien, string? telefono)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        if (string.IsNullOrWhiteSpace(titular)) return RedirectToPage(new { fid });

        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });
        if (precioPP <= 0) precioPP = Db.TravTravesias.FirstOrDefault(t => t.Id == f.TravesiaId)?.Precio ?? 0m;

        Db.TravReservas.Add(new TravReserva
        {
            FechaId = fid, Titular = titular.Trim(), Pax = Math.Max(1, pax),
            PrecioPorPersona = precioPP, Quien = Socio.Valido(quien),
            Telefono = string.IsNullOrWhiteSpace(telefono) ? null : telefono.Trim(),
            Creada = DateTime.Today
        });
        Db.SaveChanges();
        Aviso = "Pasajero anotado.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostBorrarReserva(int fid, int id)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var r = Db.TravReservas.FirstOrDefault(x => x.Id == id);
        if (r != null)
        {
            Db.TravPagos.RemoveRange(Db.TravPagos.Where(p => p.ReservaId == id));
            Db.TravReservas.Remove(r);
            Db.SaveChanges();
            Aviso = "Reserva borrada.";
        }
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostCobrar(int fid, int reservaId, string tipo,
                                      decimal monto, DateTime fecha, string quien)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        if (monto == 0) return RedirectToPage(new { fid });
        Db.TravPagos.Add(new TravPago
        {
            ReservaId = reservaId,
            Tipo = string.IsNullOrWhiteSpace(tipo) ? "Seña" : tipo,
            Monto = monto,
            Fecha = fecha == default ? DateTime.Today : fecha.Date,
            Quien = Socio.Valido(quien)
        });
        Db.SaveChanges();
        Aviso = "Cobro anotado.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostBorrarPago(int fid, int id)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var p = Db.TravPagos.FirstOrDefault(x => x.Id == id);
        if (p != null) { Db.TravPagos.Remove(p); Db.SaveChanges(); }
        return RedirectToPage(new { fid });
    }

    // ---------- CERRAR Y LIQUIDAR ----------
    //
    // Son DOS momentos, igual que seña y saldo:
    //   Cerrar    congela el número y lo manda a Compromisos. Recién acá
    //             Rentabilidad suma el 50 % de cada uno.
    //   Liquidar  es cuando la plata cambia de mano de verdad y entra a la caja.
    public IActionResult OnPostCerrar(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        CargarTodo();
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });

        var r = R(fid);
        f.Estado       = TravFecha.Cerrada;
        f.CerradaEl    = DateTime.Today;
        f.RendIngresos = r.Ingresos;
        f.RendGastos   = r.Gastos;
        f.RendCadaUno  = r.CadaUno;
        f.RendAjuste   = r.Ajuste;
        Db.SaveChanges();
        Aviso = "Salida cerrada: el número quedó congelado y la rendición pasó a Compromisos.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostReabrir(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });
        f.Estado = TravFecha.Abierta;
        f.CerradaEl = null;
        f.RendIngresos = f.RendGastos = f.RendCadaUno = f.RendAjuste = 0m;
        Db.TravLiquidaciones.RemoveRange(Db.TravLiquidaciones.Where(l => l.FechaId == fid));
        Db.SaveChanges();
        Aviso = "Salida reabierta. La rendición se deshizo.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostLiquidar(int fid, DateTime fecha)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null || f.Estado != TravFecha.Cerrada) return RedirectToPage(new { fid });

        Db.TravLiquidaciones.Add(new TravLiquidacion
        {
            FechaId = fid,
            Fecha = fecha == default ? DateTime.Today : fecha.Date,
            Monto = f.RendAjuste
        });
        f.Estado = TravFecha.Liquidada;
        Db.SaveChanges();
        Aviso = "Rendición liquidada: la plata entró a la caja de travesías.";
        return RedirectToPage(new { fid });
    }

    // Vuelve a copiar la plantilla, SIN pisar lo que ya tiene plata o tildes
    public IActionResult OnPostRehacer(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });

        var viejas = Db.TravGastos.Where(g => g.FechaId == fid).ToList();
        var tocadas = viejas.Where(g => g.Pagado || g.Sena != 0 || g.Saldo != 0
                                     || g.Liberados > 0
                                     || !string.IsNullOrWhiteSpace(g.Nota)).ToList();

        Db.TravGastos.RemoveRange(viejas.Except(tocadas));
        Db.SaveChanges();

        var yaEstan = tocadas.Select(g => g.Nombre).ToHashSet();
        var plantilla = Db.TravCostos.Where(c => c.TravesiaId == f.TravesiaId)
                                     .OrderBy(c => c.Orden).ToList();
        foreach (var c in plantilla.Where(c => !yaEstan.Contains(c.Nombre)))
            Db.TravGastos.Add(TravCalc.DesdePlantilla(c, fid));
        Db.SaveChanges();

        Aviso = tocadas.Count == 0
            ? "Operativo rehecho desde la plantilla."
            : $"Operativo rehecho. Se respetaron {tocadas.Count} fila(s) que ya tenían plata, tilde o nota.";
        return RedirectToPage(new { fid });
    }

    private static bool Si(List<string> l, int i)
    {
        var v = l.ElementAtOrDefault(i);
        return v == "1" || v == "true" || v == "on";
    }

    private static DateTime? Dia(string? s)
        => DateTime.TryParse(s, out var d) ? d.Date : null;
}
