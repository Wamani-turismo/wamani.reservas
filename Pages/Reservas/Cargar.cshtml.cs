using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Reservas;

public class CargarModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    public CargarModel(AppDbContext db, IWebHostEnvironment env)
    {
        _db = db;
        _env = env;
    }

    [BindProperty]
    public Reserva Reserva { get; set; } = new();

    // Pueden ser VARIOS comprobantes (ej: una seña pagada en 2 transferencias)
    [BindProperty]
    public List<IFormFile> SenaArchivo { get; set; } = new();

    [BindProperty]
    public List<IFormFile> SaldoArchivo { get; set; } = new();

    // Nombre que se le pone a una salida "a medida" (ej: "Termas de Reyes + Yala para Ana").
    // Se guarda en Reserva.Excursion, que es el nombre congelado de la salida, así aparece
    // en el listado, en el PDF y en Compromisos en vez del genérico "Excursión a medida".
    [BindProperty] public string? NombreAMedida { get; set; }

    // Lista de excursiones para el desplegable (con precio y mínimo en data-attributes)
    public List<Excursion> Excursiones { get; set; } = new();

    // LA COMBI: las fechas ya programadas, para elegir la salida en vez de escribir el día.
    // En este producto la fecha se decide antes de vender y lo que se venden son butacas de
    // esa salida, así que escribirla a mano es la forma segura de equivocarse: una fecha
    // mal tipeada deja al pasajero en una salida que no existe. Ver Models/SalidaCombi.cs.
    public List<SalidaCombi> SalidasCombi { get; set; } = new();

    // Las mismas salidas, listas para el navegador: el desplegable de fechas se rearma
    // solo cada vez que se cambia de excursión, así que van como datos y no como opciones.
    public string SalidasCombiJson { get; set; } = "[]";

    // Pasajeros de la reserva (datos para el seguro)
    public List<Pasajero> Pasajeros { get; set; } = new();

    [BindProperty] public List<int> PasIds { get; set; } = new();
    [BindProperty] public List<string?> PasNombres { get; set; } = new();
    [BindProperty] public List<string?> PasDnis { get; set; } = new();
    [BindProperty] public List<string?> PasFechasNac { get; set; } = new();
    [BindProperty] public List<string?> PasTelefonos { get; set; } = new();
    [BindProperty] public List<string?> PasEmails { get; set; } = new();

    public bool EsNueva => Reserva.Id == 0;

    // Las agencias y plataformas que ya se cargaron alguna vez (Ulalén, Civitatis...).
    // No es una lista fija: se arma sola con lo que hay en la base, así sumar una
    // plataforma nueva es escribirla una vez y listo, sin tocar el código.
    public List<string> Plataformas { get; set; } = new();

    private async Task CargarPlataformasAsync()
    {
        Plataformas = await _db.Reservas
            .Where(r => r.OrigenDetalle != null && r.OrigenDetalle != "")
            .Select(r => r.OrigenDetalle!)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync();
    }

    private async Task CargarExcursionesAsync()
    {
        // La "a medida" va primera: es la que se elige cuando el cliente pide algo que no
        // está en el catálogo, así no hay que buscarla entre todas.
        Excursiones = await _db.Excursiones
            .Where(e => e.Activa || Reserva.ExcursionId == e.Id)
            .OrderByDescending(e => e.EsAMedida)
            .ThenBy(e => e.Nombre)
            .ToListAsync();

        // Colaborador con acceso a una sola excursión: en el desplegable ve SÓLO la suya.
        // El desplegable muestra el precio de venta de cada excursión, así que sin este
        // filtro se le estarían mostrando los precios de todo el catálogo.
        var permitidas = Wamani.Reservas.Services.Permisos.Excursiones(User);
        if (permitidas.Count > 0)
        {
            Excursiones = Excursiones.Where(e => permitidas.Contains(e.Id)).ToList();
            if (Reserva.ExcursionId == 0 && permitidas.Count == 1) Reserva.ExcursionId = permitidas[0];
        }
    }

    // Las fechas de La Combi que se pueden vender: de hoy en adelante y no canceladas.
    // Si se está editando una reserva vieja, se suma la salida que le corresponde aunque
    // ya haya pasado, para que el desplegable no aparezca vacío y le cambie la fecha.
    private async Task CargarSalidasCombiAsync()
    {
        var hoy = DateTime.Today;
        var todas = await _db.SalidasCombi.OrderBy(s => s.Fecha).ToListAsync();

        SalidasCombi = todas
            .Where(s => (s.Fecha.Date >= hoy && s.Estado != SalidaCombi.EstadoCancelada)
                     || (s.ExcursionId == (Reserva.ExcursionId ?? 0)
                         && s.Fecha.Date == Reserva.FechaDesde.Date))
            .ToList();

        if (SalidasCombi.Count == 0) return;

        // Cuántas butacas lleva vendidas cada una. Una reserva pertenece a la salida si es
        // de la misma excursión y arranca el mismo día: la definición de salida de siempre.
        var ids = SalidasCombi.Select(s => s.ExcursionId).Distinct().ToList();
        var reservas = await _db.Reservas
            .Where(r => r.ExcursionId != null && ids.Contains(r.ExcursionId.Value))
            .Select(r => new { r.Id, r.ExcursionId, r.FechaDesde, r.CantidadPersonas })
            .ToListAsync();

        SalidasCombiJson = System.Text.Json.JsonSerializer.Serialize(
            SalidasCombi.Select(s => new
            {
                exc = s.ExcursionId,
                fecha = s.Fecha.ToString("yyyy-MM-dd"),
                butacas = s.Butacas,
                etiqueta = s.DiaSemana() + " " + s.Fecha.ToString("dd/MM/yyyy"),
                estado = s.Estado,
                // Las butacas que quedan. La reserva que se está editando no se cuenta
                // como ocupada: si no, sus propias butacas aparecerían dos veces.
                libres = Math.Max(0, s.Butacas - reservas
                    .Where(r => r.ExcursionId == s.ExcursionId
                             && r.FechaDesde.Date == s.Fecha.Date
                             && r.Id != Reserva.Id)
                    .Sum(r => r.CantidadPersonas))
            }).ToList());
    }

    public async Task<IActionResult> OnGetAsync(int? id, int? excursionId, DateTime? fecha)
    {
        if (id is null)
        {
            Reserva = new Reserva { FechaDesde = DateTime.Today, FechaHasta = DateTime.Today };

            // Viene de la grilla de La Combi ("+ Reserva" de una fecha): la excursión y el
            // día ya vienen elegidos, sólo hay que cargar al pasajero.
            if (excursionId is int exId && exId > 0) Reserva.ExcursionId = exId;
            if (fecha is DateTime f)
            {
                Reserva.FechaDesde = f.Date;
                Reserva.FechaHasta = f.Date;
            }
        }
        else
        {
            var existente = await _db.Reservas.FindAsync(id);
            if (existente is null) return RedirectToPage("/Index");

            // Colaborador limitado: sólo puede abrir reservas de SU excursión, aunque
            // escriba el número de otra a mano en la dirección.
            if (!Wamani.Reservas.Services.Permisos.Puede(User, existente.ExcursionId ?? 0))
                return RedirectToPage("/Operativo/Index");
            Reserva = existente;

            Pasajeros = await _db.Pasajeros
                .Where(p => p.ReservaId == existente.Id)
                .OrderBy(p => p.Id)
                .ToListAsync();
        }

        await CargarExcursionesAsync();
        await CargarPlataformasAsync();
        await CargarSalidasCombiAsync();

        // Las reservas que entraron por el formulario público de La Combi antes de este
        // arreglo quedaron guardadas como Origen="Web" con el detalle "La Combi". "Web"
        // no existe en el desplegable, así que el campo aparecía vacío y al guardar se
        // perdía el dato. Se traduce acá al abrir, y queda bien al primer guardado.
        if (string.Equals(Reserva.Origen, "Web", StringComparison.OrdinalIgnoreCase))
        {
            Reserva.Origen = Wamani.Reservas.Models.Reserva.OrigenCombi;
            Reserva.OrigenDetalle = null;
        }

        // Si la reserva es de una salida a medida, el campo del nombre arranca con el que
        // ya tenía guardado (no con el genérico del catálogo).
        var excSel = Excursiones.FirstOrDefault(e => e.Id == Reserva.ExcursionId);
        if (excSel is not null && excSel.EsAMedida) NombreAMedida = Reserva.Excursion;

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        // Cuánta plata había cobrada ANTES de este guardado. Se usa al final para
        // anotar en Actividad quién movió dinero y cuánto (ver Services/Registro.cs).
        decimal cobradoAntes = 0m;
        Wamani.Reservas.Models.Reserva? previa = null;
        if (Reserva.Id != 0)
        {
            previa = await _db.Reservas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == Reserva.Id);
            cobradoAntes = previa?.Cobrado() ?? 0m;
        }

        // Buscar la excursión elegida para congelar nombre/precio/mínimo
        var exc = Reserva.ExcursionId is null
            ? null
            : await _db.Excursiones.FindAsync(Reserva.ExcursionId);

        if (exc is null)
            ModelState.AddModelError("Reserva.ExcursionId", "Elegí una excursión de la lista.");

        if (Reserva.FechaHasta < Reserva.FechaDesde)
            ModelState.AddModelError("Reserva.FechaHasta", "La fecha 'hasta' no puede ser anterior a la fecha 'desde'.");

        // LA COMBI: la reserva tiene que caer en una fecha programada.
        //
        // Si cae en un día que no está en la grilla, el pasajero queda en una salida que
        // no existe: no aparece en La Combi, no se le cuentan las butacas y nadie se
        // entera hasta el día del viaje. Es el único error que este producto no perdona,
        // así que se frena acá con el camino para resolverlo escrito en el aviso.
        if (exc is not null && exc.EsCombi)
        {
            var hayFecha = await _db.SalidasCombi.AnyAsync(s =>
                s.ExcursionId == exc.Id && s.Fecha.Date == Reserva.FechaDesde.Date);
            if (!hayFecha)
                ModelState.AddModelError("Reserva.FechaDesde",
                    $"La Combi no sale el {Reserva.FechaDesde:dd/MM/yyyy}. Elegí una de las fechas programadas en el desplegable de arriba; si falta la fecha, cargala primero en La Combi de Wamani.");
        }

        // Una salida a medida necesita nombre propio: si no, todas se llaman igual y no se
        // distinguen en el listado ni en el comprobante del cliente.
        if (exc is not null && exc.EsAMedida && string.IsNullOrWhiteSpace(NombreAMedida))
            ModelState.AddModelError("NombreAMedida", "Poné un nombre para esta salida a medida.");

        // DE DÓNDE VINO: obligatorio.
        //
        // El campo existía desde el 05/11/2026 pero era opcional, y en diciembre de 2026
        // quedó vacío en 6 de las 10 reservas del mes: el 61,5 % de lo vendido sin saber
        // qué canal lo trajo. Con la pauta en dos plataformas a la vez eso deja de ser un
        // dato suelto y pasa a ser la diferencia entre poder decidir dónde poner la plata
        // o no: sin esto, el informe del mes no puede responder qué campaña vende.
        //
        // Se pide en dos casos, y en ninguno más:
        //   - reserva nueva (Id == 0): siempre, sin excepción;
        //   - reserva que YA tenía origen cargado: para que no se borre sin querer.
        // Una reserva vieja que nunca tuvo origen (las anteriores al campo) se puede seguir
        // guardando en blanco, así cobrar un saldo de una reserva de agosto no obliga a
        // inventar de dónde vino.
        string? origenLimpio = string.IsNullOrWhiteSpace(Reserva.Origen) ? null : Reserva.Origen!.Trim();
        var teniaOrigen = !string.IsNullOrWhiteSpace(previa?.Origen);
        if (origenLimpio is null && (Reserva.Id == 0 || teniaOrigen))
        {
            ModelState.AddModelError("Reserva.Origen", Reserva.Id == 0
                ? "Falta lo más importante para medir: elegí de dónde vino este cliente."
                : "Esta reserva ya tenía de dónde vino cargado. No lo dejes en blanco.");
        }

        // Si el canal es una agencia o plataforma, sin el nombre el dato no sirve:
        // "Agencia o plataforma" solo no dice si fue Civitatis, Ulalén u otra.
        if (origenLimpio == Wamani.Reservas.Models.Reserva.OrigenAgencia
            && string.IsNullOrWhiteSpace(Reserva.OrigenDetalle))
        {
            ModelState.AddModelError("Reserva.OrigenDetalle",
                "Escribí cuál agencia o plataforma fue.");
        }

        if (!ModelState.IsValid)
        {
            await CargarExcursionesAsync();
            await CargarPlataformasAsync();
            await CargarSalidasCombiAsync();
            return Page();
        }

        // Congelar datos de la excursión en la reserva
        Reserva.Excursion = exc!.Nombre;
        Reserva.MinimoPersonas = exc.MinimoPersonas;
        Reserva.EsTravesia = exc.EsTravesia;

        // La "a medida" no tiene precio de catálogo: siempre se escribe a mano, y lleva el
        // nombre que se le puso en la reserva en vez del genérico del catálogo.
        if (exc.EsAMedida)
        {
            Reserva.PrecioManual = true;
            Reserva.Excursion = NombreAMedida!.Trim();
        }

        // Si NO es precio manual, se toma el del catálogo. Si es manual, se respeta el escrito.
        //
        // OJO: sólo en el ALTA. En una reserva que YA EXISTE el precio quedó congelado el día
        // que se cargó — es lo que se acordó con el cliente. Releerlo del catálogo acá hacía que
        // abrir la reserva para corregir cualquier dato (un teléfono, un mail) le pegara el
        // precio de HOY sin avisar: si entremedio se había actualizado el precio de la
        // excursión, esa reserva vieja pasaba a valer el precio nuevo. Para actualizar precios
        // a propósito está el botón "Ajustar precios" del listado de Reservas.
        //
        // Si en la pantalla se cambió la excursión de la reserva, el formulario ya manda el
        // precio de la nueva (lo pone el JS de Cargar.cshtml), así que se respeta igual.
        // El `<= 0` es la red: si por lo que sea llega vacío, se cae al precio del catálogo
        // en vez de guardar una reserva en cero.
        if (!Reserva.PrecioManual && (Reserva.Id == 0 || Reserva.PrecioPorPersona <= 0))
            Reserva.PrecioPorPersona = exc.PrecioPorPersona;

        // Normalizar estado manual: "" => null (automático)
        if (string.IsNullOrWhiteSpace(Reserva.EstadoManual))
            Reserva.EstadoManual = null;

        // El alta guarda la entidad tal cual (no copia campo por campo como la edición),
        // así que el origen se deja prolijo acá: sin espacios de más y con el detalle sólo
        // cuando el canal es una agencia, igual que en el guardado de una reserva existente.
        Reserva.Origen = origenLimpio;
        Reserva.OrigenDetalle = origenLimpio == Wamani.Reservas.Models.Reserva.OrigenAgencia
            ? (string.IsNullOrWhiteSpace(Reserva.OrigenDetalle) ? null : Reserva.OrigenDetalle!.Trim())
            : null;

        // Si cargaste un monto sin poner el día, se toma el de hoy (la Financiera usa esa
        // fecha para saber en qué MES entró la plata).
        if ((Reserva.SenaMonto ?? 0) > 0 && Reserva.SenaFecha is null) Reserva.SenaFecha = DateTime.Today;
        if ((Reserva.SaldoMonto ?? 0) > 0 && Reserva.SaldoFecha is null) Reserva.SaldoFecha = DateTime.Today;

        if (Reserva.Id == 0)
        {
            // ---- Alta ----
            Reserva.CreadaEl = DateTime.Now;
            Reserva.SenaComprobante = await GuardarArchivosAsync(SenaArchivo, null);
            Reserva.SaldoComprobante = await GuardarArchivosAsync(SaldoArchivo, null);
            _db.Reservas.Add(Reserva);
        }
        else
        {
            // ---- Edición ----
            var db = await _db.Reservas.FindAsync(Reserva.Id);
            if (db is null) return RedirectToPage("/Index");

            db.ExcursionId = Reserva.ExcursionId;
            db.Excursion = Reserva.Excursion;
            db.PrecioPorPersona = Reserva.PrecioPorPersona;
            db.PrecioManual = Reserva.PrecioManual;
            db.MinimoPersonas = Reserva.MinimoPersonas;
            db.EsTravesia = Reserva.EsTravesia;
            db.NombreCliente = Reserva.NombreCliente;
            db.CantidadPersonas = Reserva.CantidadPersonas;
            db.Telefono = Reserva.Telefono;
            db.Email = Reserva.Email;
            db.FechaDesde = Reserva.FechaDesde;
            db.FechaHasta = Reserva.FechaHasta;
            db.DescuentoPct = Reserva.DescuentoPct;
            db.DescuentoMonto = Reserva.DescuentoMonto;
            db.DescuentoMotivo = Reserva.DescuentoMotivo;
            db.CantidadMenores = Reserva.CantidadMenores;
            db.Origen = origenLimpio;
            // El detalle sólo tiene sentido si el canal es una agencia o plataforma.
            db.OrigenDetalle = origenLimpio == Wamani.Reservas.Models.Reserva.OrigenAgencia
                ? (string.IsNullOrWhiteSpace(Reserva.OrigenDetalle) ? null : Reserva.OrigenDetalle!.Trim())
                : null;

            db.SenaMonto = Reserva.SenaMonto;
            db.SenaFecha = Reserva.SenaFecha;
            db.SenaRecibioPor = Reserva.SenaRecibioPor;

            db.SaldoMonto = Reserva.SaldoMonto;
            db.SaldoFecha = Reserva.SaldoFecha;
            db.SaldoRecibioPor = Reserva.SaldoRecibioPor;

            db.EstadoManual = Reserva.EstadoManual;

            // Los comprobantes nuevos se AGREGAN a los que ya había (no los pisan)
            db.SenaComprobante = await GuardarArchivosAsync(SenaArchivo, db.SenaComprobante);
            db.SaldoComprobante = await GuardarArchivosAsync(SaldoArchivo, db.SaldoComprobante);
        }

        await _db.SaveChangesAsync();

        // ---- Pasajeros (datos para el seguro) ----
        var reservaId = Reserva.Id;
        var pasExistentes = await _db.Pasajeros.Where(p => p.ReservaId == reservaId).ToListAsync();
        var pasIdsEnviados = new HashSet<int>();

        for (int i = 0; i < PasNombres.Count; i++)
        {
            var nombre = (PasNombres[i] ?? "").Trim();
            var pasId = i < PasIds.Count ? PasIds[i] : 0;
            var dni = (i < PasDnis.Count ? PasDnis[i] : null)?.Trim();
            var tel = (i < PasTelefonos.Count ? PasTelefonos[i] : null)?.Trim();
            var mail = (i < PasEmails.Count ? PasEmails[i] : null)?.Trim();
            DateTime? fnac = null;
            var fnacTxt = i < PasFechasNac.Count ? PasFechasNac[i] : null;
            if (!string.IsNullOrWhiteSpace(fnacTxt) && DateTime.TryParse(fnacTxt, out var f)) fnac = f;

            var vacio = string.IsNullOrWhiteSpace(nombre) && string.IsNullOrWhiteSpace(dni)
                     && string.IsNullOrWhiteSpace(tel) && string.IsNullOrWhiteSpace(mail) && fnac is null;

            Pasajero? p;
            if (pasId == 0)
            {
                if (vacio) continue;   // fila nueva vacía → ignorar
                p = new Pasajero { ReservaId = reservaId };
                _db.Pasajeros.Add(p);
            }
            else
            {
                p = pasExistentes.FirstOrDefault(x => x.Id == pasId);
                if (p is null) continue;
                pasIdsEnviados.Add(pasId);
                if (vacio) { _db.Pasajeros.Remove(p); continue; }
            }

            p.NombreCompleto = nombre;
            p.Dni = string.IsNullOrWhiteSpace(dni) ? null : dni;
            p.FechaNacimiento = fnac;
            p.Telefono = string.IsNullOrWhiteSpace(tel) ? null : tel;
            p.Email = string.IsNullOrWhiteSpace(mail) ? null : mail;
        }

        // Borrar los pasajeros que se quitaron en la pantalla
        foreach (var e in pasExistentes)
            if (!pasIdsEnviados.Contains(e.Id))
                _db.Pasajeros.Remove(e);

        await _db.SaveChangesAsync();

        // Anotar quién movió plata con este guardado (la diferencia con lo que había antes)
        var guardada = await _db.Reservas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == Reserva.Id);
        if (guardada is not null)
        {
            Wamani.Reservas.Services.Registro.Anotar(_db, User, "Reserva",
                $"{guardada.Excursion} · {guardada.FechaDesde:dd/MM/yyyy} · {guardada.NombreCliente}",
                guardada.ExcursionId, guardada.Cobrado() - cobradoAntes);
            await _db.SaveChangesAsync();
        }

        // Un colaborador con acceso limitado no puede entrar al listado general de reservas:
        // lo mandamos a la lista de su propia excursión, que sí tiene permitida.
        if (Wamani.Reservas.Services.Permisos.EsLimitado(User) && guardada?.ExcursionId is int exId)
            return RedirectToPage("/Operativo/Reservas", new { excursionId = exId });

        // Le pasamos el id al listado para que revise si hay otras reservas en la misma
        // salida (excursión + fecha) y muestre el modal de aviso si corresponde.
        var idGuardado = Reserva.Id;
        return RedirectToPage("/Reservas/Index", new
        {
            Aviso = "Reserva guardada correctamente ✔",
            AvisoCoincidenciaId = idGuardado
        });
    }

    // Descarga el PDF con los datos de los pasajeros para mandarle al seguro
    public async Task<IActionResult> OnGetPdfSeguroAsync(int id)
    {
        var r = await _db.Reservas.FindAsync(id);
        if (r is null) return RedirectToPage("/Reservas/Index");

        var pas = await _db.Pasajeros
            .Where(p => p.ReservaId == id)
            .OrderBy(p => p.Id)
            .ToListAsync();

        var pdf = Services.SeguroPdf.Generar(r, pas);
        var nombre = $"Seguro - {r.NombreCliente} - {r.FechaDesde:dd-MM-yyyy}.pdf";
        return File(pdf, "application/pdf", nombre);
    }

    public async Task<IActionResult> OnPostEliminarAsync(int id)
    {
        var r = await _db.Reservas.FindAsync(id);
        if (r is not null)
        {
            var excursionId = r.ExcursionId;
            var fecha = r.FechaDesde;
            var pas = await _db.Pasajeros.Where(p => p.ReservaId == id).ToListAsync();
            _db.Pasajeros.RemoveRange(pas);
            _db.Reservas.Remove(r);
            await _db.SaveChangesAsync();
            await Wamani.Reservas.Services.LimpiezaSalida
                .BorrarOperativoSiSalidaVaciaAsync(_db, excursionId, fecha);
        }
        return RedirectToPage("/Reservas/Index", new { Aviso = "Reserva eliminada." });
    }

    // Guarda uno o varios comprobantes conservando el nombre original,
    // y los agrega a los que ya estaban cargados.
    private async Task<string?> GuardarArchivosAsync(IEnumerable<IFormFile>? archivos, string? actual)
    {
        var carpeta = Wamani.Reservas.Services.Comprobantes.Carpeta(_env);
        return await Wamani.Reservas.Services.Adjuntos.AgregarAsync(archivos, carpeta, actual);
    }
}
