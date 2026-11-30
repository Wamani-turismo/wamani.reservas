using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Combi;

// LA GRILLA DE LA COMBI.
//
// Es la única pantalla exclusiva de este producto, y existe por una razón: en La Combi la
// fecha se decide antes de vender. Acá quedan cargadas las salidas del verano y lo que se
// mira es cuántas butacas se vendieron y cuántas quedan. Cuando entra un pasajero se carga
// como reserva de siempre, eligiendo la fecha de la lista: no hay que armar ninguna salida.
//
// Las cuentas de plata NO se hacen acá. Se piden a RentabilidadCalc, que es el mismo
// cálculo que usan Excursiones y Rentabilidad, así un cambio de costos se ve en los tres
// lugares igual y no hay dos verdades.
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    [TempData] public string? Aviso { get; set; }

    // Por defecto se ven las salidas de hoy en adelante: son las que se venden.
    [BindProperty(SupportsGet = true)] public bool Todas { get; set; }

    public List<Excursion> Combis { get; set; } = new();

    // Una fila de la grilla: la fecha programada más lo que se vendió de ella.
    public class Fila
    {
        public SalidaCombi Salida { get; set; } = new();
        public Excursion? Excursion { get; set; }
        public int Vendidas { get; set; }          // butacas ocupadas (pasajeros)
        public int Reservas { get; set; }          // cuántas reservas la componen
        public decimal Cobrado { get; set; }
        public decimal Pendiente { get; set; }
        public int ButacasParaEmpatar { get; set; }
        public decimal GananciaHoy { get; set; }   // con las butacas vendidas hasta ahora

        public int Libres => Math.Max(0, Salida.Butacas - Vendidas);
        public bool Llena => Vendidas >= Salida.Butacas;
        public bool Sobrevendida => Vendidas > Salida.Butacas;
        public int FaltanParaEmpatar =>
            ButacasParaEmpatar == 0 ? 0 : Math.Max(0, ButacasParaEmpatar - Vendidas);
        public bool Empata => ButacasParaEmpatar > 0 && Vendidas >= ButacasParaEmpatar;
        public bool Paso => Salida.Fecha.Date < DateTime.Today;
    }

    public List<Fila> Filas { get; set; } = new();

    // Totales del resumen de arriba (sólo de las salidas que se están mostrando)
    public int TotalButacas => Filas.Where(f => !f.Paso).Sum(f => f.Salida.Butacas);
    public int TotalVendidas => Filas.Where(f => !f.Paso).Sum(f => f.Vendidas);
    public decimal TotalCobrado => Filas.Where(f => !f.Paso).Sum(f => f.Cobrado);
    public decimal TotalPendiente => Filas.Where(f => !f.Paso).Sum(f => f.Pendiente);

    // ---- Cargar una fecha nueva ----
    [BindProperty] public SalidaCombi Nueva { get; set; } = new();

    // ---- Cargar una tanda de fechas de una vez (una por semana, por ejemplo) ----
    [BindProperty] public int SerieExcursionId { get; set; }
    [BindProperty] public DateTime SerieDesde { get; set; } = DateTime.Today;
    [BindProperty] public int SerieCada { get; set; } = 7;
    [BindProperty] public int SerieCuantas { get; set; } = 4;
    [BindProperty] public int SerieButacas { get; set; } = 19;

    public async Task OnGetAsync() => await CargarAsync();

    private async Task CargarAsync()
    {
        Combis = await _db.Excursiones
            .Where(e => e.EsCombi)
            .OrderBy(e => e.Nombre)
            .ToListAsync();

        var porId = Combis.ToDictionary(e => e.Id);

        var salidas = await _db.SalidasCombi.OrderBy(s => s.Fecha).ToListAsync();
        if (!Todas)
        {
            var hoy = DateTime.Today;
            salidas = salidas.Where(s => s.Fecha.Date >= hoy).ToList();
        }

        if (salidas.Count == 0) { Filas = new(); return; }

        // Las reservas de las excursiones de combi, para contar butacas por fecha.
        var ids = salidas.Select(s => s.ExcursionId).Distinct().ToList();
        var reservas = await _db.Reservas
            .Where(r => r.ExcursionId != null && ids.Contains(r.ExcursionId.Value))
            .ToListAsync();

        // Los costos, una sola vez, para el punto de equilibrio de cada excursión.
        var gastos = (await _db.GastosExcursion.Where(g => ids.Contains(g.ExcursionId)).ToListAsync())
            .GroupBy(g => g.ExcursionId).ToDictionary(g => g.Key, g => g.ToList());
        var etapas = (await _db.EtapasExcursion.Where(x => ids.Contains(x.ExcursionId)).ToListAsync())
            .GroupBy(x => x.ExcursionId).ToDictionary(g => g.Key, g => g.ToList());

        var empatar = new Dictionary<int, int>();
        foreach (var e in Combis)
            empatar[e.Id] = RentabilidadCalc.PersonasParaEmpatar(
                e, gastos.GetValueOrDefault(e.Id) ?? new(), etapas.GetValueOrDefault(e.Id) ?? new());

        Filas = salidas.Select(s =>
        {
            // La reserva pertenece a la salida si es de la misma excursión y arranca el
            // mismo día: es exactamente la definición de salida que usa todo el sistema.
            var deLaSalida = reservas
                .Where(r => r.ExcursionId == s.ExcursionId && r.FechaDesde.Date == s.Fecha.Date)
                .ToList();

            var exc = porId.GetValueOrDefault(s.ExcursionId);
            var vendidas = deLaSalida.Sum(r => r.CantidadPersonas);
            var gs = gastos.GetValueOrDefault(s.ExcursionId) ?? new();
            var ets = etapas.GetValueOrDefault(s.ExcursionId) ?? new();

            return new Fila
            {
                Salida = s,
                Excursion = exc,
                Vendidas = vendidas,
                Reservas = deLaSalida.Count,
                Cobrado = deLaSalida.Sum(r => r.Cobrado()),
                Pendiente = deLaSalida.Sum(r => r.Pendiente()),
                ButacasParaEmpatar = empatar.GetValueOrDefault(s.ExcursionId),
                // Lo que da la salida con las butacas vendidas HOY. Con 0 vendidas es el
                // costo de que la combi salga vacía, en negativo: lo que se pierde.
                GananciaHoy = exc is null
                    ? 0
                    : deLaSalida.Sum(r => r.TotalConDescuento()) - RentabilidadCalc.Costo(gs, ets, vendidas)
            };
        }).ToList();
    }

    // ---------- Cargar una fecha ----------
    public async Task<IActionResult> OnPostAgregarAsync()
    {
        var exc = await _db.Excursiones.FirstOrDefaultAsync(e => e.Id == Nueva.ExcursionId && e.EsCombi);
        if (exc is null)
        {
            Aviso = "Elegí una salida de La Combi. Si no está en la lista, hay que crearla en Excursiones y tildarle \"Es una salida de La Combi de Wamani\".";
            return RedirectToPage(new { Todas });
        }

        if (await ExisteAsync(exc.Id, Nueva.Fecha))
        {
            Aviso = $"Ya estaba cargada {exc.Nombre} para el {Nueva.Fecha:dd/MM/yyyy}.";
            return RedirectToPage(new { Todas });
        }

        _db.SalidasCombi.Add(new SalidaCombi
        {
            ExcursionId = exc.Id,
            Fecha = Nueva.Fecha.Date,
            Butacas = Butacas(Nueva.Butacas, exc),
            Estado = SalidaCombi.EstadoValido(Nueva.Estado),
            Nota = string.IsNullOrWhiteSpace(Nueva.Nota) ? null : Nueva.Nota.Trim()
        });
        await _db.SaveChangesAsync();

        Aviso = $"Fecha cargada: {exc.Nombre} · {Nueva.Fecha:dd/MM/yyyy} ✔";
        return RedirectToPage(new { Todas });
    }

    // ---------- Cargar una tanda (una por semana) ----------
    //
    // Es el caso real: se arma la temporada de una vez. Se saltea sola cualquier fecha que
    // ya estuviera cargada, así se puede volver a correr para estirar la grilla sin
    // duplicar nada.
    public async Task<IActionResult> OnPostSerieAsync()
    {
        var exc = await _db.Excursiones.FirstOrDefaultAsync(e => e.Id == SerieExcursionId && e.EsCombi);
        if (exc is null)
        {
            Aviso = "Elegí una salida de La Combi para armar la tanda de fechas.";
            return RedirectToPage(new { Todas });
        }

        var cada = SerieCada < 1 ? 7 : (SerieCada > 60 ? 60 : SerieCada);
        var cuantas = SerieCuantas < 1 ? 1 : (SerieCuantas > 40 ? 40 : SerieCuantas);
        var butacas = Butacas(SerieButacas, exc);

        int cargadas = 0, repetidas = 0;
        for (int i = 0; i < cuantas; i++)
        {
            var fecha = SerieDesde.Date.AddDays(cada * i);
            if (await ExisteAsync(exc.Id, fecha)) { repetidas++; continue; }
            _db.SalidasCombi.Add(new SalidaCombi
            {
                ExcursionId = exc.Id, Fecha = fecha, Butacas = butacas,
                Estado = SalidaCombi.EstadoAbierta
            });
            cargadas++;
        }
        await _db.SaveChangesAsync();

        Aviso = $"{exc.Nombre}: {cargadas} fecha(s) cargadas"
              + (repetidas > 0 ? $", {repetidas} ya estaban." : " ✔");
        return RedirectToPage(new { Todas });
    }

    // ---------- Editar una fecha ya cargada ----------
    public async Task<IActionResult> OnPostEditarAsync(int id, DateTime fecha, int butacas,
        string? estado, string? nota)
    {
        var s = await _db.SalidasCombi.FindAsync(id);
        if (s is null) return RedirectToPage(new { Todas });

        var exc = await _db.Excursiones.FindAsync(s.ExcursionId);

        // Si se corre la fecha, las reservas que ya estaban vendidas para el día viejo NO
        // se mueven solas: quedarían colgadas y la salida nueva saldría vacía. Para eso
        // está la herramienta de Mantenimiento, que mueve reserva y operativo juntos.
        if (s.Fecha.Date != fecha.Date)
        {
            var vendidas = await _db.Reservas.CountAsync(r =>
                r.ExcursionId == s.ExcursionId && r.FechaDesde.Date == s.Fecha.Date);
            if (vendidas > 0)
            {
                Aviso = $"No se puede cambiar la fecha: esta salida ya tiene {vendidas} reserva(s) vendida(s) para el {s.Fecha:dd/MM/yyyy}. Para correrla de día usá Mantenimiento → correr una salida de fecha, que mueve las reservas y el operativo juntos.";
                return RedirectToPage(new { Todas });
            }
            if (await ExisteAsync(s.ExcursionId, fecha))
            {
                Aviso = $"Ya hay una salida de {exc?.Nombre} el {fecha:dd/MM/yyyy}.";
                return RedirectToPage(new { Todas });
            }
            s.Fecha = fecha.Date;
        }

        s.Butacas = Butacas(butacas, exc);
        s.Estado = SalidaCombi.EstadoValido(estado);
        s.Nota = string.IsNullOrWhiteSpace(nota) ? null : nota.Trim();
        await _db.SaveChangesAsync();

        Aviso = "Cambios guardados ✔";
        return RedirectToPage(new { Todas });
    }

    // ---------- Borrar una fecha ----------
    //
    // Sólo se borra una fecha sin vender. Si ya tiene pasajeros, el camino es ponerla en
    // "Cancelada": las reservas y la plata siguen existiendo y hay que resolverlas a mano.
    public async Task<IActionResult> OnPostEliminarAsync(int id)
    {
        var s = await _db.SalidasCombi.FindAsync(id);
        if (s is null) return RedirectToPage(new { Todas });

        var vendidas = await _db.Reservas.CountAsync(r =>
            r.ExcursionId == s.ExcursionId && r.FechaDesde.Date == s.Fecha.Date);
        if (vendidas > 0)
        {
            Aviso = $"Esa salida tiene {vendidas} reserva(s) cargada(s): no se borra. Si no sale, ponela en \"Cancelada\" y resolvé las reservas una por una.";
            return RedirectToPage(new { Todas });
        }

        _db.SalidasCombi.Remove(s);
        await _db.SaveChangesAsync();
        Aviso = "Fecha borrada.";
        return RedirectToPage(new { Todas });
    }

    private async Task<bool> ExisteAsync(int excursionId, DateTime fecha)
        => await _db.SalidasCombi.AnyAsync(x =>
            x.ExcursionId == excursionId && x.Fecha.Date == fecha.Date);

    // Si no se escribió un cupo, se toma el máximo de la excursión; si tampoco, 19 (la
    // traffic de siempre). Nunca queda en cero, que dejaría la salida sin butacas.
    private static int Butacas(int pedido, Excursion? exc)
    {
        if (pedido >= 1 && pedido <= 60) return pedido;
        if (exc is not null && exc.MaximoPersonas >= 1) return exc.MaximoPersonas;
        return 19;
    }
}
