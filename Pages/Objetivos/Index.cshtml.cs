using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Objetivos;

// El tablero de trabajo de los socios. Ver Models/Objetivos.cs para el porqué
// de cada campo.
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public Sprint? Actual { get; set; }
    public List<Tarea> Tareas { get; set; } = new();
    public List<Sprint> Cerrados { get; set; } = new();

    public DateTime Hoy { get; set; }

    // Filtro por persona: null o vacío = todos
    [BindProperty(SupportsGet = true)]
    public string? Quien { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Aviso { get; set; }

    // Cuántas de las del sprint están terminadas
    public int DelSprint => Tareas.Count(t => t.SprintId != null && t.SprintId == Actual?.Id);
    public int Cerradas => Tareas.Count(t => t.SprintId != null && t.SprintId == Actual?.Id && t.EstaTerminada);

    private string YoSoy()
    {
        var n = User.Identity?.Name;
        return string.IsNullOrWhiteSpace(n) ? "alguien" : n;
    }

    public async Task OnGetAsync()
    {
        Hoy = Reloj.HoyJujuy();

        Actual = await _db.Sprints
            .Where(s => !s.Cerrado)
            .OrderByDescending(s => s.Desde)
            .FirstOrDefaultAsync();

        var consulta = _db.Tareas.Where(t => !t.Archivada);

        if (!string.IsNullOrWhiteSpace(Quien))
            consulta = consulta.Where(t => t.Responsable == Quien || t.Apoyo == Quien);

        Tareas = await consulta
            .OrderBy(t => t.Orden)
            .ThenBy(t => t.Limite ?? new DateTime(2100, 1, 1))
            .ThenBy(t => t.Id)
            .ToListAsync();

        Cerrados = await _db.Sprints
            .Where(s => s.Cerrado)
            .OrderByDescending(s => s.Hasta)
            .Take(6)
            .ToListAsync();
    }

    // ── Volcar una idea al buzón, de una línea ────────────────────────────────
    public async Task<IActionResult> OnPostAgregarAsync(string titulo, string? area,
        string? responsable, string? mes)
    {
        titulo = (titulo ?? "").Trim();
        if (titulo.Length == 0)
            return RedirectToPage(new { Aviso = "Escribí de qué se trata." });

        if (titulo.Length > 200) titulo = titulo.Substring(0, 200);

        DateTime? mesDestino = null;
        if (!string.IsNullOrWhiteSpace(mes) && DateTime.TryParse(mes + "-01", out var m))
            mesDestino = new DateTime(m.Year, m.Month, 1);

        _db.Tareas.Add(new Tarea
        {
            Titulo = titulo,
            Area = string.IsNullOrWhiteSpace(area) ? "Otro" : area,
            Responsable = responsable ?? "",
            Estado = "Buzón",
            Mes = mesDestino,
            CreadaEl = Reloj.AhoraJujuy(),
            CreadaPor = YoSoy()
        });
        await _db.SaveChangesAsync();

        return RedirectToPage(new { Quien, Aviso = "Anotada en el buzón." });
    }

    // ── Mover de columna. La llama el tablero cuando se suelta una tarjeta ────
    public async Task<IActionResult> OnPostMoverAsync(int id, string estado, int orden)
    {
        if (!Tarea.Estados.Contains(estado))
            return new JsonResult(new { ok = false, error = "Esa columna no existe." });

        var t = await _db.Tareas.FindAsync(id);
        if (t is null)
            return new JsonResult(new { ok = false, error = "No encontré esa tarea." });

        var abierto = await _db.Sprints
            .Where(s => !s.Cerrado)
            .OrderByDescending(s => s.Desde)
            .FirstOrDefaultAsync();

        // Sacar una tarea del buzón es comprometerla a una quincena. Si no hay
        // ninguna abierta, no hay a qué comprometerla: se frena acá. Es lo que
        // hace que "abrir la quincena" signifique algo y no sea un botón suelto.
        if (abierto is null && estado != "Buzón")
            return new JsonResult(new
            {
                ok = false,
                error = "Primero abrí la quincena. Sin sprint abierto no hay a qué comprometer la tarea."
            });

        var ahora = Reloj.AhoraJujuy();
        var antes = t.Estado;

        if (antes != estado)
        {
            _db.TareaMovimientos.Add(new TareaMovimiento
            {
                TareaId = t.Id, Fecha = ahora, Quien = YoSoy(), De = antes, A = estado
            });
        }

        t.Estado = estado;
        t.Orden = orden;

        // Sacarla del buzón la compromete al sprint abierto. Devolverla al
        // buzón la saca del sprint: es la única forma de que el número de
        // "comprometidas" signifique algo.
        if (estado == "Buzón")
        {
            t.SprintId = null;
            t.EsperandoA = null;
        }
        else if (t.SprintId is null && abierto is not null)
        {
            t.SprintId = abierto.Id;
        }

        if (estado != "En pausa") t.EsperandoA = null;

        if (estado == "Terminada")
        {
            if (t.TerminadaEl is null)
            {
                t.TerminadaEl = ahora;
                t.TerminadaPor = YoSoy();
            }
        }
        else
        {
            t.TerminadaEl = null;
            t.TerminadaPor = null;
            t.AceptadaPor = null;
            t.AceptadaEl = null;
        }

        await _db.SaveChangesAsync();
        return new JsonResult(new { ok = true });
    }

    // ── Guardar los datos de una tarjeta ──────────────────────────────────────
    public async Task<IActionResult> OnPostGuardarAsync(int id, string titulo, string? detalle,
        string? area, string? responsable, string? apoyo, string? limite, string? esperandoA,
        string? mes)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is null) return RedirectToPage(new { Quien, Aviso = "No encontré esa tarea." });

        titulo = (titulo ?? "").Trim();
        if (titulo.Length == 0)
            return RedirectToPage(new { Quien, Aviso = "La tarea necesita un título." });
        if (titulo.Length > 200) titulo = titulo.Substring(0, 200);

        t.Titulo = titulo;
        t.Detalle = string.IsNullOrWhiteSpace(detalle) ? null : detalle.Trim();
        t.Area = string.IsNullOrWhiteSpace(area) ? "Otro" : area;
        t.Responsable = responsable ?? "";
        t.Apoyo = string.IsNullOrWhiteSpace(apoyo) ? null : apoyo;
        t.EsperandoA = string.IsNullOrWhiteSpace(esperandoA) ? null : esperandoA.Trim();

        t.Limite = DateTime.TryParse(limite, out var f) ? f.Date : null;

        if (!string.IsNullOrWhiteSpace(mes) && DateTime.TryParse(mes + "-01", out var m))
            t.Mes = new DateTime(m.Year, m.Month, 1);
        else
            t.Mes = null;

        await _db.SaveChangesAsync();
        return RedirectToPage(new { Quien, Aviso = "Tarea guardada ✔" });
    }

    // ── El otro socio la da por cerrada de verdad ─────────────────────────────
    public async Task<IActionResult> OnPostAceptarAsync(int id)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is null) return RedirectToPage(new { Quien });

        if (!t.EstaTerminada)
            return RedirectToPage(new { Quien, Aviso = "Esa tarea todavía no está en Terminada." });

        var yo = YoSoy();
        if (t.TerminadaPor == yo)
            return RedirectToPage(new { Quien, Aviso = "La tiene que aceptar otro socio, no el que la hizo." });

        t.AceptadaPor = yo;
        t.AceptadaEl = Reloj.AhoraJujuy();
        await _db.SaveChangesAsync();

        return RedirectToPage(new { Quien, Aviso = "Aceptada ✔" });
    }

    public async Task<IActionResult> OnPostEliminarAsync(int id)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is not null)
        {
            var movs = _db.TareaMovimientos.Where(m => m.TareaId == id);
            _db.TareaMovimientos.RemoveRange(movs);
            _db.Tareas.Remove(t);
            await _db.SaveChangesAsync();
        }
        return RedirectToPage(new { Quien, Aviso = "Tarea borrada." });
    }

    // ── Abrir la quincena ─────────────────────────────────────────────────────
    public async Task<IActionResult> OnPostAbrirSprintAsync(string? desde, string? hasta)
    {
        var yaHay = await _db.Sprints.AnyAsync(s => !s.Cerrado);
        if (yaHay)
            return RedirectToPage(new { Quien, Aviso = "Ya hay un sprint abierto. Cerralo antes de abrir otro." });

        var d = DateTime.TryParse(desde, out var d1) ? d1.Date : Reloj.HoyJujuy();
        var h = DateTime.TryParse(hasta, out var h1) ? h1.Date : d.AddDays(11);
        if (h < d) h = d.AddDays(11);

        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");

        _db.Sprints.Add(new Sprint
        {
            Nombre = "Sprint " + d.ToString("dd/MM", ci) + " – " + h.ToString("dd/MM", ci),
            Desde = d,
            Hasta = h,
            Comprometidas = 0,
            CreadoEl = Reloj.AhoraJujuy()
        });
        await _db.SaveChangesAsync();

        return RedirectToPage(new { Quien, Aviso = "Sprint abierto. Arrastrá al tablero lo que entra." });
    }

    // ── Cerrar la quincena: lo que no se terminó se arrastra ──────────────────
    public async Task<IActionResult> OnPostCerrarSprintAsync(string? balance)
    {
        var s = await _db.Sprints
            .Where(x => !x.Cerrado)
            .OrderByDescending(x => x.Desde)
            .FirstOrDefaultAsync();

        if (s is null)
            return RedirectToPage(new { Quien, Aviso = "No hay ningún sprint abierto." });

        var delSprint = await _db.Tareas.Where(t => t.SprintId == s.Id).ToListAsync();

        var terminadas = delSprint.Count(t => t.EstaTerminada);
        var arrastradas = 0;

        foreach (var t in delSprint)
        {
            if (t.EstaTerminada)
            {
                // Las que están cerradas y además aceptadas salen del tablero.
                // Las cerradas que nadie miró se quedan a la vista a propósito.
                if (t.Aceptada) t.Archivada = true;
            }
            else
            {
                t.SprintId = null;
                t.Estado = "Buzón";
                t.EsperandoA = null;
                t.Arrastres += 1;
                arrastradas++;
            }
        }

        s.Cerrado = true;
        s.CerradoEl = Reloj.AhoraJujuy();
        s.Comprometidas = delSprint.Count;
        s.Balance = string.IsNullOrWhiteSpace(balance)
            ? terminadas + " de " + delSprint.Count + " cerradas"
            : balance.Trim();

        await _db.SaveChangesAsync();

        return RedirectToPage(new
        {
            Quien,
            Aviso = "Sprint cerrado: " + terminadas + " de " + delSprint.Count +
                    " terminadas y " + arrastradas + " al buzón."
        });
    }
}
