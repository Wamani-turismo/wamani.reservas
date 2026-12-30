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

    // Las filas que hay que mostrar y contar en cada salida, por Id de fecha.
    // Ver Proyectar: no son siempre las que estan guardadas.
    public Dictionary<int, List<TravGasto>> FilasPorSalida { get; private set; } = new();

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
        FilasPorSalida = new Dictionary<int, List<TravGasto>>();
        foreach (var f in Fechas)
        {
            var t = Travesias.FirstOrDefault(x => x.Id == f.TravesiaId) ?? new TravTravesia();
            var res = Reservas.Where(r => r.FechaId == f.Id).ToList();
            var ids = res.Select(r => r.Id).ToHashSet();
            var plan = Costos.Where(c => c.TravesiaId == f.TravesiaId).ToList();
            var filas = Proyectar(f, Gastos.Where(g => g.FechaId == f.Id).ToList(),
                                  plan, hayGente: res.Count > 0);
            FilasPorSalida[f.Id] = filas;
            Rend[f.Id] = TravCalc.Calcular(
                t, f, res,
                Pagos.Where(p => ids.Contains(p.ReservaId)),
                filas,
                Extras.Where(e => e.FechaId == f.Id),
                plan);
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

    // ---------- EL SELLO DE QUIEN TOCO ----------
    //
    // Trabajamos de a dos empresas: cuando un numero esta mal, lo primero que
    // hay que saber es de quien es. Cada fila que se guarda queda firmada.
    public string QuienSoy
        => string.IsNullOrWhiteSpace(User?.Identity?.Name) ? "?" : User!.Identity!.Name!;

    protected void Firmar(TravGasto g)   { g.QuienToco = QuienSoy; g.TocadoEl = Reloj.AhoraJujuy(); }
    protected void Firmar(TravCosto c)   { c.QuienToco = QuienSoy; c.TocadoEl = Reloj.AhoraJujuy(); }
    protected void Firmar(TravReserva r) { r.QuienToco = QuienSoy; r.TocadoEl = Reloj.AhoraJujuy(); }
    protected void Firmar(TravExtra e)   { e.QuienToco = QuienSoy; e.TocadoEl = Reloj.AhoraJujuy(); }
    protected void Firmar(TravPago p)    { p.QuienToco = QuienSoy; p.TocadoEl = Reloj.AhoraJujuy(); }

    // Como se lee el sello en pantalla: "Lautaro · 17/12".
    public static string Sello(string? quien, DateTime? cuando)
    {
        if (string.IsNullOrWhiteSpace(quien)) return "";
        return cuando == null ? quien! : $"{quien} \u00b7 {cuando:dd/MM}";
    }

    // ---------- LA SALIDA QUE TODAVIA NO SALIO A LA VENTA ----------
    //
    // Congelar los costos el dia que se abre el operativo esta bien cuando ya
    // hay gente anotada: lo que se le cobro al pasajero no se mueve mas.
    // Pero una salida de 2027 sin una sola reserva no tiene nada que congelar,
    // y mientras se termina de cargar la travesia el operativo mostraba $ 0
    // donde los costos ya decian 20.000. Eso no puede pasar: lo que se carga
    // tiene que ser lo que se ve.
    //
    // Entonces: mientras la salida este ABIERTA y SIN NADIE ANOTADO, el
    // operativo sigue a los costos solo. En cuanto entra la primera reserva
    // queda congelado como siempre.
    //
    // Nunca se tocan las filas que ya tienen plata, tilde, nota o comprobante,
    // ni las que se agregaron a mano en esta salida.
    //
    // OJO CON COMO SE HACE ESTO. Antes la salida se "sincronizaba" escribiendo en
    // la base cada vez que alguien ABRIA la pantalla del operativo. Eso traia dos
    // problemas feos:
    //   - una salida que nadie habia mirado no tenia ni una fila, asi que el
    //     Resumen y Compromisos la contaban en CERO y la mostraban como "pagado";
    //   - y mirarla la materializaba, o sea que el "falta pagar" de la empresa
    //     cambiaba solo por entrar a ver. Un GET nunca puede escribir.
    // Ahora no se escribe nada: las filas se ARMAN EN MEMORIA desde la plantilla
    // y la plata se congela en el unico momento en que corresponde, que es cuando
    // entra la primera reserva (ver CongelarOperativo).
    public static List<TravGasto> Proyectar(TravFecha f, List<TravGasto> guardados,
                                            List<TravCosto> plantilla, bool hayGente)
    {
        if (plantilla.Count == 0) return guardados;

        // Manda la plantilla mientras la salida este abierta y sin nadie anotado.
        // Tambien cuando todavia no hay ni una fila guardada: ahi no hay nada
        // congelado que respetar, y mostrar cero seria mentir.
        var sigueLaPlantilla = guardados.Count == 0 || (f.EstaAbierta && !hayGente);
        if (!sigueLaPlantilla) return guardados;

        var filas = new List<TravGasto>();
        var usadas = new HashSet<int>();
        foreach (var c in plantilla.OrderBy(c => c.Orden).ThenBy(c => c.Id))
        {
            var vieja = guardados.FirstOrDefault(g => g.CostoId == c.Id && !usadas.Contains(g.Id))
                     ?? guardados.FirstOrDefault(g => g.CostoId == 0 && g.Nombre == c.Nombre
                                                   && !usadas.Contains(g.Id));
            if (vieja != null) usadas.Add(vieja.Id);

            // Una fila ya trabajada es lo que de verdad se pago: queda como esta.
            if (vieja != null && TienePlata(vieja)) { filas.Add(vieja); continue; }

            var fila = TravCalc.DesdePlantilla(c, f.Id);
            if (vieja != null)
            {
                // Se conserva lo que es de ESTA salida y no de la plantilla.
                fila.Id              = vieja.Id;
                fila.Paga            = vieja.Paga;
                fila.FueraDelReparto = vieja.FueraDelReparto;
                fila.QuienToco       = vieja.QuienToco;
                fila.TocadoEl        = vieja.TocadoEl;
                // La nota solo se conserva si la escribieron en ESTA salida. La que
                // bajo del molde se vuelve a leer del molde, que es donde se corrige.
                fila.NotaPropia      = vieja.NotaPropia;
                if (vieja.NotaPropia && !string.IsNullOrWhiteSpace(vieja.Nota))
                    fila.Nota = vieja.Nota;
            }
            filas.Add(fila);
        }

        // Lo que ya tenia plata y no esta mas en la plantilla no se pierde nunca.
        filas.AddRange(guardados.Where(g => !usadas.Contains(g.Id) && TienePlata(g)));
        return filas;
    }

    // VOLCAR EL MOLDE A TODAS LAS SALIDAS DE LA TRAVESIA.
    //
    // Asi es como trabajan las travesias, y es distinto de las excursiones: la
    // fecha esta puesta de antemano y el costo es UNO SOLO para todas las salidas.
    // Entonces, lo que se guarda en "Costos de la travesia" se vuelca tal cual a
    // las nueve salidas, tengan gente o no. La diferencia entre teorico y real
    // nace cuando se corrige algo en el operativo de UNA salida, no por el dia que
    // se abrio la pantalla.
    //
    // Lo unico que no se pisa nunca es una fila que ya tiene plata encima (seña,
    // saldo, el tilde de pagado o un comprobante): eso ya se pago. Las salidas
    // cerradas tampoco se tocan: su rendicion ya esta acordada con Canuto.
    protected (int salidas, int precios, int nuevas, int sacadas) VolcarATodas(int travesiaId)
    {
        var fechas = Db.TravFechas.Where(f => f.TravesiaId == travesiaId && f.Estado == TravFecha.Abierta)
                                  .OrderBy(f => f.Fecha).ToList();
        int salidas = 0, precios = 0, nuevas = 0, sacadas = 0;
        foreach (var f in fechas)
        {
            // Las que no tienen ni una fila guardada siguen el molde solas
            // (TravBase.Proyectar): no hace falta escribirles nada.
            if (!Db.TravGastos.Any(g => g.FechaId == f.Id)) continue;

            var (p, n, x) = TraerPrecios(f.Id, borrarLasQueNoEstan: true);
            precios += p; nuevas += n; sacadas += x;
            if (p > 0 || n > 0 || x > 0) salidas++;
        }
        return (salidas, precios, nuevas, sacadas);
    }

    // CONGELAR EL OPERATIVO: la foto de los costos del dia que entro la primera
    // reserva. Desde ese momento lo que se le cobro al pasajero no se mueve mas.
    // Se llama al anotar gente, que es cuando pasa de verdad.
    protected void CongelarOperativo(int fechaId)
    {
        if (Db.TravFechas.All(x => x.Id != fechaId)) return;
        AsegurarOperativo(fechaId);
        TraerPrecios(fechaId, borrarLasQueNoEstan: true);
    }

    // TRAER LOS PRECIOS DE LOS COSTOS a una salida ya abierta. Pisa el precio,
    // los cuantos, los dias y los liberados de las filas que todavia no tienen
    // plata encima. Devuelve cuantas cambio, cuantas agrego y cuantas saco.
    protected (int precios, int nuevas, int sacadas) TraerPrecios(int fechaId, bool borrarLasQueNoEstan)
    {
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fechaId);
        if (f == null) return (0, 0, 0);

        var plantilla = Db.TravCostos.Where(c => c.TravesiaId == f.TravesiaId)
                                     .OrderBy(c => c.Orden).ThenBy(c => c.Id).ToList();
        if (plantilla.Count == 0) return (0, 0, 0);

        var gastos = Db.TravGastos.Where(g => g.FechaId == fechaId).ToList();
        int precios = 0, nuevas = 0, sacadas = 0;
        var usadas = new HashSet<int>();

        foreach (var c in plantilla)
        {
            var fila = gastos.FirstOrDefault(g => g.CostoId == c.Id && !usadas.Contains(g.Id))
                    ?? gastos.FirstOrDefault(g => g.CostoId == 0 && g.Nombre == c.Nombre
                                               && !usadas.Contains(g.Id));
            if (fila == null)
            {
                Db.TravGastos.Add(TravCalc.DesdePlantilla(c, fechaId));
                nuevas++;
                continue;
            }
            usadas.Add(fila.Id);

            if (TienePlata(fila))
            {
                // Ya se pago: el nombre se acomoda, la plata no se toca.
                fila.CostoId = c.Id;
                fila.Nombre  = c.Nombre;
                fila.Grupo   = c.Grupo;
                fila.Base    = c.Base;
                fila.Orden   = c.Orden;
                continue;
            }

            if (fila.Precio != c.Precio || fila.Cuantos != c.Cuantos || fila.Dias != c.Dias)
                precios++;
            ConLaPlantilla(fila, c);
        }

        // Las que se borraron de los costos y en esta salida no se usaron nunca.
        // En el operativo de una travesia no se pueden agregar filas a mano:
        // todas salen de la plantilla. Por eso una fila que ya no tiene pareja
        // alla es una fila borrada, aunque le falte el CostoId por ser vieja.
        if (borrarLasQueNoEstan)
        {
            var sobran = gastos.Where(g => !usadas.Contains(g.Id)
                                        && !TienePlata(g)).ToList();
            Db.TravGastos.RemoveRange(sobran);
            sacadas = sobran.Count;
        }

        Db.SaveChanges();
        return (precios, nuevas, sacadas);
    }

    // Una fila "ya trabajada": tiene PLATA encima (seña, saldo, el tilde de pagado
    // o un comprobante subido). Esas no las pisa nunca nadie automaticamente.
    //
    // OJO: la NOTA ya no cuenta como plata. Contaba, y era un problema serio: casi
    // todas las filas de Iruya traen la nota del molde ("incluye cena y desayuno"),
    // asi que el molde NO se volcaba a ninguna de ellas y el operativo se quedaba
    // con precios viejos para siempre. Una nota no es plata pagada.
    // La nota escrita a mano igual se respeta: ver ConLaPlantilla.
    protected static bool TienePlata(TravGasto g)
        => g.Pagado || g.Sena != 0 || g.Saldo != 0
        || !string.IsNullOrWhiteSpace(g.Comprobante);

    // Deja la fila como dice el molde. Lo unico que NO se pisa es la nota escrita
    // a mano EN ESTA SALIDA, que se reconoce por el tilde NotaPropia.
    //
    // OJO, ACA ESTUVO EL BUG (29/12/2026): antes la nota se copiaba solo si la fila
    // la tenia vacia. Pero la fila nace de la plantilla CON la nota de la plantilla,
    // asi que nunca mas estaba vacia y corregir la nota en los costos no llegaba a
    // ninguna salida. Lautaro arreglo el detalle de los viaticos del guia de Alto
    // Calilegua, el precio bajo a las dos salidas y la nota no: la de junio la tuvo
    // que reescribir a mano y la de agosto quedo diciendo lo viejo.
    private static void ConLaPlantilla(TravGasto fila, TravCosto c)
    {
        fila.CostoId   = c.Id;
        fila.Nombre    = c.Nombre;
        fila.Grupo     = c.Grupo;
        fila.Base      = c.Base;
        fila.Orden     = c.Orden;
        fila.Precio    = c.Precio;
        fila.Cuantos   = c.Cuantos;
        fila.Dias      = c.Dias;
        fila.Liberados = c.Base == BaseCosto.Guia ? c.Liberados : 0;
        if (!fila.NotaPropia) fila.Nota = c.Nota;
    }

    // ¿LA NOTA QUE MANDARON ES DE ESTA SALIDA O ES LA DEL MOLDE? Lo que se compara
    // es el texto: si escriben lo mismo que dicen los costos, la fila sigue atada
    // al molde y se va a actualizar sola la proxima vez. Si escriben otra cosa, es
    // una nota de esta salida y no la pisa nadie.
    //
    // Se borra la nota (queda vacia) y la fila vuelve a seguir al molde.
    protected static bool NotaEsPropia(string? nota, TravCosto? molde)
    {
        if (string.IsNullOrWhiteSpace(nota)) return false;
        var delMolde = (molde?.Nota ?? "").Replace("\r", "").Trim();
        return nota.Replace("\r", "").Trim() != delMolde;
    }

    // CUANTO SE DESPEGO EL OPERATIVO DE LOS COSTOS. Para el cartel de arriba
    // en las salidas que ya tienen gente y por eso no se sincronizan solas.
    public (int distintas, int faltan, int sobran) Desfasaje(int fechaId)
    {
        var f = Fechas.FirstOrDefault(x => x.Id == fechaId);
        if (f == null) return (0, 0, 0);
        var plantilla = Costos.Where(c => c.TravesiaId == f.TravesiaId).ToList();
        if (plantilla.Count == 0) return (0, 0, 0);
        var gastos = Gastos.Where(g => g.FechaId == fechaId).ToList();

        int distintas = 0, faltan = 0;
        var usadas = new HashSet<int>();
        foreach (var c in plantilla)
        {
            var fila = gastos.FirstOrDefault(g => g.CostoId == c.Id && !usadas.Contains(g.Id))
                    ?? gastos.FirstOrDefault(g => g.CostoId == 0 && g.Nombre == c.Nombre
                                               && !usadas.Contains(g.Id));
            if (fila == null) { faltan++; continue; }
            usadas.Add(fila.Id);
            if (!TienePlata(fila) &&
                (fila.Precio != c.Precio || fila.Cuantos != c.Cuantos || fila.Dias != c.Dias))
                distintas++;
        }
        var sobran = gastos.Count(g => !usadas.Contains(g.Id) && !TienePlata(g));
        return (distintas, faltan, sobran);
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

    // Canuto entra con un usuario propio: ve SOLO las travesias (el candado esta
    // en Program.cs) y adentro TRABAJA COMO UNO MAS. Carga sus gastos, carga sus
    // pagos, corrige precios y ve lo que cargamos nosotros.
    //
    // Hasta el 27/12/2026 no editaba nada, y estaba mal: la mitad de esta plata
    // es de ellos y la mitad de los gastos los hacen ellos. Lo que cuida que no
    // se mezcle no es prohibirles tocar, es que CADA FILA QUEDA FIRMADA con quien
    // la cargo (QuienToco / TocadoEl, ver Firmar mas arriba y la pantalla Quien
    // cargo que). Trabajamos de a dos empresas: el numero mal cargado tiene que
    // tener nombre, no estar prohibido.
    //
    // Se reconoce por el permiso del usuario; cualquier otro es socio de Wamani.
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
    // Adentro de las travesias editan los dos lados por igual.
    public bool PuedeEditar => true;
}
