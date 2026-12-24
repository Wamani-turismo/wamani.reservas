using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Objetivos;

// El tablero de trabajo de los socios. Ver Models/Objetivos.cs.
//
// REGLA DE ORO DE ESTA PANTALLA: entrás y ves el trabajo. No hay ningún botón
// que apretar antes. La quincena corre sola con el calendario (ver Quincena()),
// y el resumen del sprint es algo que se MIRA cuando uno quiere, no una puerta
// que haya que abrir para poder trabajar.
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

    // Qué parte del buzón se muestra: mes (por defecto), quince, proximo,
    // adelante, todo.
    [BindProperty(SupportsGet = true)]
    public string? Cuando { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Aviso { get; set; }

    // Cuántas tareas hay en cada tramo del buzón. Van en los botones del filtro
    // para que nunca parezca que algo se perdió.
    public Dictionary<string, int> Cuentas { get; set; } = new();

    public List<Tarea> Buzon { get; set; } = new();

    public int DelSprint { get; set; }
    public int Cerradas { get; set; }

    private string YoSoy()
    {
        var n = User.Identity?.Name;
        return string.IsNullOrWhiteSpace(n) ? "alguien" : n;
    }

    // ── La quincena corre sola ────────────────────────────────────────────────
    //
    // Nadie abre ni cierra nada. Si no hay quincena viva se crea la de esta
    // semana (lunes a viernes de la siguiente), y cuando se pasa la fecha se
    // cierra sola y arranca la que sigue. Lo que no se terminó suma un arrastre
    // y SIGUE DONDE ESTÁ: no se le borra el trabajo a nadie de un día para el
    // otro, sólo queda marcado que ya lleva dos quincenas.
    private async Task<Sprint> Quincena(DateTime hoy)
    {
        var s = await _db.Sprints
            .Where(x => !x.Cerrado)
            .OrderByDescending(x => x.Desde)
            .FirstOrDefaultAsync();

        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");

        Sprint Nueva(DateTime desde)
        {
            var hasta = desde.AddDays(11);
            var n = new Sprint
            {
                Nombre = "Quincena " + desde.ToString("dd/MM", ci) + " – " + hasta.ToString("dd/MM", ci),
                Desde = desde,
                Hasta = hasta,
                CreadoEl = Reloj.AhoraJujuy()
            };
            _db.Sprints.Add(n);
            return n;
        }

        if (s is null)
        {
            // El lunes de esta semana
            var lunes = hoy.AddDays(-(((int)hoy.DayOfWeek + 6) % 7));
            s = Nueva(lunes);
            await _db.SaveChangesAsync();
            return s;
        }

        // Se pasó de fecha: cerrarla y abrir la que sigue, tantas veces como
        // haga falta (si nadie entró en un mes, se ponen al día de una).
        var vueltas = 0;
        while (s.Hasta.Date < hoy.Date && vueltas < 60)
        {
            vueltas++;

            var suyas = await _db.Tareas
                .Where(t => t.SprintId == s.Id && !t.Archivada)
                .ToListAsync();

            var listas = suyas.Count(t => t.EstaTerminada);

            var siguiente = Nueva(s.Hasta.AddDays(3));
            await _db.SaveChangesAsync();   // para que la nueva tenga Id

            foreach (var t in suyas)
            {
                if (t.EstaTerminada && t.Aceptada)
                {
                    t.Archivada = true;     // cerrada y mirada por otro: a la historia
                }
                else
                {
                    t.SprintId = siguiente.Id;
                    if (!t.EstaEnBuzon) t.Arrastres += 1;
                }
            }

            s.Cerrado = true;
            s.CerradoEl = Reloj.AhoraJujuy();
            s.Comprometidas = suyas.Count(t => !t.EstaEnBuzon);
            s.Balance = listas + " de " + s.Comprometidas + " cerradas";

            await _db.SaveChangesAsync();
            s = siguiente;
        }

        return s;
    }

    public async Task OnGetAsync()
    {
        Hoy = Reloj.HoyJujuy();
        Actual = await Quincena(Hoy);

        var consulta = _db.Tareas.Where(t => !t.Archivada);

        if (!string.IsNullOrWhiteSpace(Quien))
            consulta = consulta.Where(t => t.Responsable == Quien || t.Apoyo == Quien);

        Tareas = await consulta
            .OrderBy(t => t.Orden)
            .ThenBy(t => t.Limite ?? new DateTime(2100, 1, 1))
            .ThenBy(t => t.Id)
            .ToListAsync();

        // Las cuatro columnas de trabajo se ven SIEMPRE enteras. El filtro es
        // sólo del buzón, que es donde se planifica.
        var enBuzon = Tareas.Where(t => t.EstaEnBuzon).ToList();

        var mesActual = new DateTime(Hoy.Year, Hoy.Month, 1);
        var mesProximo = mesActual.AddMonths(1);
        var enQuince = Hoy.AddDays(15);

        bool EsteMes(Tarea t) => t.Mes is null || t.Mes.Value == mesActual;
        bool Quince(Tarea t) => t.Limite.HasValue && t.Limite.Value.Date <= enQuince;
        bool Proximo(Tarea t) => t.Mes.HasValue && t.Mes.Value == mesProximo;
        bool Adelante(Tarea t) => t.Mes.HasValue && t.Mes.Value > mesProximo;

        Cuentas = new Dictionary<string, int>
        {
            ["mes"]      = enBuzon.Count(EsteMes),
            ["quince"]   = enBuzon.Count(Quince),
            ["proximo"]  = enBuzon.Count(Proximo),
            ["adelante"] = enBuzon.Count(Adelante),
            ["todo"]     = enBuzon.Count
        };

        Buzon = (Cuando ?? "mes") switch
        {
            "quince"   => enBuzon.Where(Quince).ToList(),
            "proximo"  => enBuzon.Where(Proximo).ToList(),
            "adelante" => enBuzon.Where(Adelante).ToList(),
            "todo"     => enBuzon,
            _          => enBuzon.Where(EsteMes).ToList()
        };

        var deLaQuincena = Tareas.Where(t => t.SprintId == Actual.Id && !t.EstaEnBuzon).ToList();
        DelSprint = deLaQuincena.Count;
        Cerradas = deLaQuincena.Count(t => t.EstaTerminada);

        Cerrados = await _db.Sprints
            .Where(x => x.Cerrado && x.Comprometidas > 0)
            .OrderByDescending(x => x.Hasta)
            .Take(8)
            .ToListAsync();
    }

    // ── Volcar una idea al buzón, de una línea ────────────────────────────────
    public async Task<IActionResult> OnPostAgregarAsync(string titulo, string? area,
        string? responsable, string? mes)
    {
        titulo = (titulo ?? "").Trim();
        if (titulo.Length == 0)
            return RedirectToPage(new { Quien, Cuando, Aviso = "Escribí de qué se trata." });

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

        return RedirectToPage(new { Quien, Cuando, Aviso = "Anotada en el buzón." });
    }

    // ── Mover de columna. La llama el tablero cuando se suelta una tarjeta ────
    public async Task<IActionResult> OnPostMoverAsync(int id, string estado, int orden)
    {
        if (!Tarea.Estados.Contains(estado))
            return new JsonResult(new { ok = false, error = "Esa columna no existe." });

        var t = await _db.Tareas.FindAsync(id);
        if (t is null)
            return new JsonResult(new { ok = false, error = "No encontré esa tarea." });

        var hoy = Reloj.HoyJujuy();
        var quincena = await Quincena(hoy);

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

        // Sacarla del buzón la mete en la quincena en curso; devolverla al
        // buzón la saca. Eso pasa solo, sin que nadie apriete nada.
        t.SprintId = estado == "Buzón" ? null : quincena.Id;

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
        string? area, string? responsable, string? apoyo, string? limite, string? mes)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is null) return RedirectToPage(new { Quien, Cuando, Aviso = "No encontré esa tarea." });

        titulo = (titulo ?? "").Trim();
        if (titulo.Length == 0)
            return RedirectToPage(new { Quien, Cuando, Aviso = "La tarea necesita un título." });
        if (titulo.Length > 200) titulo = titulo.Substring(0, 200);

        t.Titulo = titulo;
        t.Detalle = string.IsNullOrWhiteSpace(detalle) ? null : detalle.Trim();
        t.Area = string.IsNullOrWhiteSpace(area) ? "Otro" : area;
        t.Responsable = responsable ?? "";
        t.Apoyo = string.IsNullOrWhiteSpace(apoyo) ? null : apoyo;

        t.Limite = DateTime.TryParse(limite, out var f) ? f.Date : null;

        if (!string.IsNullOrWhiteSpace(mes) && DateTime.TryParse(mes + "-01", out var m))
            t.Mes = new DateTime(m.Year, m.Month, 1);
        else
            t.Mes = null;

        await _db.SaveChangesAsync();
        return RedirectToPage(new { Quien, Cuando, Aviso = "Tarea guardada ✔" });
    }

    // ── El otro socio la da por cerrada de verdad ─────────────────────────────
    public async Task<IActionResult> OnPostAceptarAsync(int id)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is null) return RedirectToPage(new { Quien, Cuando });

        if (!t.EstaTerminada)
            return RedirectToPage(new { Quien, Cuando, Aviso = "Esa tarea todavía no está en Terminada." });

        // Quien no la puede aceptar es EL QUE LA HIZO, o sea el responsable.
        // No importa quién la haya arrastrado a Terminada: si la tarea es de
        // Lucho, la puede dar por buena cualquiera de los otros dos.
        var yo = YoSoy();
        if (t.EsDe(yo))
            return RedirectToPage(new { Quien, Cuando,
                Aviso = "Esa tarea es tuya: la tiene que dar por buena otro." });

        t.AceptadaPor = yo;
        t.AceptadaEl = Reloj.AhoraJujuy();
        await _db.SaveChangesAsync();

        return RedirectToPage(new { Quien, Cuando, Aviso = "Aceptada ✔" });
    }

    // ── La nota a mano de la tarjeta ──────────────────────────────────────────
    //
    // Se escribe y se guarda sin abrir nada ni recargar la pantalla. Devuelve
    // la firma ya armada para que el renglón se actualice en el momento.
    public async Task<IActionResult> OnPostNotaAsync(int id, string? nota)
    {
        var t = await _db.Tareas.FindAsync(id);
        if (t is null) return new JsonResult(new { ok = false, error = "No encontré esa tarea." });

        nota = (nota ?? "").Trim();
        if (nota.Length > 300) nota = nota.Substring(0, 300);

        if (nota.Length == 0)
        {
            t.Nota = null;
            t.NotaPor = null;
            t.NotaEl = null;
        }
        else if (t.Nota != nota)
        {
            t.Nota = nota;
            t.NotaPor = YoSoy();
            t.NotaEl = Reloj.AhoraJujuy();
        }

        await _db.SaveChangesAsync();

        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
        var firma = t.NotaEl.HasValue
            ? "— " + t.NotaPor + " · " + t.NotaEl.Value.ToString("dd/MM", ci)
            : "";

        return new JsonResult(new { ok = true, firma });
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
        return RedirectToPage(new { Quien, Cuando, Aviso = "Tarea borrada." });
    }
}
