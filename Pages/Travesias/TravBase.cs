using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// La base de las nueve pantallas de Travesias. Carga todo de una y arma las
// rendiciones, asi cada pantalla se ocupa solo de mostrar lo suyo.
public abstract class TravBase : PageModel
{
    protected readonly AppDbContext Db;
    protected TravBase(AppDbContext db) => Db = db;

    public List<TravTravesia> Travesias { get; private set; } = new();
    public List<TravFecha> Fechas { get; private set; } = new();
    public List<TravReserva> Reservas { get; private set; } = new();
    public List<TravPago> Pagos { get; private set; } = new();
    public List<TravGasto> Gastos { get; private set; } = new();
    public List<TravExtra> Extras { get; private set; } = new();
    public List<TravLiquidacion> Liquidaciones { get; private set; } = new();
    public List<TravCosto> Costos { get; private set; } = new();

    // La cuenta de cada salida, por Id de fecha
    public Dictionary<int, TravCalc.Rendicion> Rend { get; private set; } = new();
    public TravCalc.Globales Totales { get; private set; } = new();

    [TempData] public string? Aviso { get; set; }

    protected void CargarTodo()
    {
        Travesias    = Db.TravTravesias.AsNoTracking().OrderBy(t => t.Orden).ThenBy(t => t.Id).ToList();
        Costos       = Db.TravCostos.AsNoTracking().OrderBy(c => c.Orden).ThenBy(c => c.Id).ToList();
        Fechas       = Db.TravFechas.AsNoTracking().OrderBy(f => f.Fecha).ToList();
        Reservas     = Db.TravReservas.AsNoTracking().ToList();
        Pagos        = Db.TravPagos.AsNoTracking().ToList();
        Gastos       = Db.TravGastos.AsNoTracking().OrderBy(g => g.Orden).ThenBy(g => g.Id).ToList();
        Extras       = Db.TravExtras.AsNoTracking().OrderByDescending(e => e.Fecha).ToList();
        Liquidaciones= Db.TravLiquidaciones.AsNoTracking().ToList();

        Rend = new Dictionary<int, TravCalc.Rendicion>();
        foreach (var f in Fechas)
        {
            var t = Travesias.FirstOrDefault(x => x.Id == f.TravesiaId) ?? new TravTravesia();
            var res = Reservas.Where(r => r.FechaId == f.Id).ToList();
            var ids = res.Select(r => r.Id).ToHashSet();
            Rend[f.Id] = TravCalc.Calcular(
                t, f, res,
                Pagos.Where(p => ids.Contains(p.ReservaId)),
                Gastos.Where(g => g.FechaId == f.Id),
                Extras.Where(e => e.FechaId == f.Id),
                Costos.Where(c => c.TravesiaId == f.TravesiaId));
        }

        Totales = TravCalc.Sumar(
            Fechas.Select(f => (f, Rend[f.Id])),
            Extras.Where(e => e.FechaId == null),
            Liquidaciones);
    }

    // ---- atajos para las vistas ----
    public TravTravesia Trav(int travesiaId)
        => Travesias.FirstOrDefault(t => t.Id == travesiaId) ?? new TravTravesia { Nombre = "(sin travesia)" };

    public TravTravesia TravDeFecha(int fechaId)
    {
        var f = Fechas.FirstOrDefault(x => x.Id == fechaId);
        return f == null ? new TravTravesia { Nombre = "(sin travesia)" } : Trav(f.TravesiaId);
    }

    public TravCalc.Rendicion R(int fechaId)
        => Rend.TryGetValue(fechaId, out var r) ? r : new TravCalc.Rendicion();

    // Cuando una salida esta cerrada manda la FOTO, no el calculo de hoy.
    public decimal CadaUnoFirme(TravFecha f)
        => f.EstaCerrada ? f.RendCadaUno : R(f.Id).CadaUno;

    public decimal AjusteFirme(TravFecha f)
        => f.EstaCerrada ? f.RendAjuste : R(f.Id).Ajuste;

    // El rango de dias de una salida, como en la placa: "1 › 5 may"
    public string Rango(TravFecha f)
    {
        var t = Trav(f.TravesiaId);
        var hasta = f.Fecha.AddDays(Math.Max(1, t.Dias) - 1);
        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
        string Mes(DateTime d) => ci.DateTimeFormat.GetAbbreviatedMonthName(d.Month).TrimEnd('.');
        return f.Fecha.Month == hasta.Month
            ? $"{f.Fecha.Day} › {hasta.Day} {Mes(hasta)}"
            : $"{f.Fecha.Day} {Mes(f.Fecha)} › {hasta.Day} {Mes(hasta)}";
    }

    // El operativo de una salida se copia de la plantilla la PRIMERA vez que se
    // abre, y despues queda congelado: cambiar un precio en los costos no toca
    // las salidas ya abiertas. Igual que en el resto del sistema.
    protected List<TravGasto> AsegurarOperativo(int fechaId)
    {
        var ya = Db.TravGastos.Where(g => g.FechaId == fechaId).OrderBy(g => g.Orden).ToList();
        if (ya.Count > 0) return ya;

        var fecha = Db.TravFechas.FirstOrDefault(f => f.Id == fechaId);
        if (fecha == null) return ya;

        var plantilla = Db.TravCostos.Where(c => c.TravesiaId == fecha.TravesiaId)
                                     .OrderBy(c => c.Orden).ToList();
        if (plantilla.Count == 0) return ya;

        foreach (var c in plantilla) Db.TravGastos.Add(TravCalc.DesdePlantilla(c, fechaId));
        Db.SaveChanges();
        return Db.TravGastos.Where(g => g.FechaId == fechaId).OrderBy(g => g.Orden).ToList();
    }

    // PASAR LOS COSTOS NUEVOS A UNA SALIDA YA ABIERTA.
    //
    // Agrega las filas que se cargaron despues y corrige el nombre, el grupo y la
    // base de las que se renombraron. NO toca precios ni plata: los costos de una
    // salida quedan congelados el dia que se abre (lo mismo que en las excursiones).
    // Devuelve: cuantas agrego y a cuantas les corrigio el nombre.
    protected (int nuevas, int renombradas) PasarPlantilla(int fechaId)
    {
        var fecha = Db.TravFechas.FirstOrDefault(f => f.Id == fechaId);
        if (fecha == null) return (0, 0);

        var plantilla = Db.TravCostos.Where(c => c.TravesiaId == fecha.TravesiaId)
                                     .OrderBy(c => c.Orden).ToList();
        var gastos = Db.TravGastos.Where(g => g.FechaId == fechaId).ToList();
        if (plantilla.Count == 0 || gastos.Count == 0) return (0, 0);

        int nuevas = 0, renombradas = 0;
        foreach (var c in plantilla)
        {
            // Primero por id; si la fila es de antes de que existiera el id, por nombre.
            var fila = gastos.FirstOrDefault(g => g.CostoId == c.Id)
                    ?? gastos.FirstOrDefault(g => g.CostoId == 0 && g.Nombre == c.Nombre);

            if (fila == null)
            {
                Db.TravGastos.Add(TravCalc.DesdePlantilla(c, fechaId));
                nuevas++;
                continue;
            }

            fila.CostoId = c.Id;
            if (fila.Nombre != c.Nombre) { fila.Nombre = c.Nombre; renombradas++; }
            fila.Grupo = c.Grupo;
            fila.Base  = c.Base;
            fila.Orden = c.Orden;
        }
        Db.SaveChanges();
        return (nuevas, renombradas);
    }

    // La plata, siempre escrita igual en las nueve pantallas.
    public static string Money(decimal m)
    {
        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
        var n = Math.Round(m);
        return (n < 0 ? "\u2212$ " : "$ ") + Math.Abs(n).ToString("N0", ci);
    }

    // Para los campos <input type="number">: siempre con punto y sin separadores,
    // que es lo unico que el navegador acepta.
    public static string Num(decimal d)
    {
        var n = decimal.Round(d, 2);
        return (n == decimal.Truncate(n) ? decimal.Truncate(n) : n)
               .ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string Money0(decimal m) => m == 0 ? "\u2014" : Money(m);

    // Canuto entra con un usuario propio y VE TODO, pero no edita nada.
    // Se reconoce por el nombre de usuario; cualquier otro es socio de Wamani.
    private bool? _canuto;
    public bool EsCanuto
    {
        get
        {
            if (_canuto.HasValue) return _canuto.Value;
            var idTxt = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            _canuto = int.TryParse(idTxt, out var uid)
                && Db.Usuarios.AsNoTracking().Any(u => u.Id == uid && u.SoloTravesias);
            return _canuto.Value;
        }
    }
    public bool PuedeEditar => !EsCanuto;
}
