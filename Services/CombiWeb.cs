using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services;

// LA PÁGINA PÚBLICA DE LA COMBI (wamaniturismo.com/la-combi/).
//
// Es la primera pantalla del sistema donde reserva el pasajero solo, sin que nadie le
// conteste. Por eso NO tiene nada escrito a mano: los destinos, las fechas, el precio de
// la butaca y los lugares que quedan salen de la grilla de La Combi (SalidasCombi) y de
// las reservas cargadas. El día que cambien un precio en Excursiones, la web cambia sola.
//
// Lo que NO hace, a propósito: no cobra. El pasajero completa el formulario, se le guarda
// el lugar 24 horas y transfiere al alias de Wamani. Cobrar con tarjeta costaría entre
// 1,8% y 7,6% de comisión y obligaría a tener botón de arrepentimiento (Resolución
// 424/2020) y los diez días del artículo 34 de la ley 24.240. Recibir una transferencia
// no cuesta nada y no cierra una compra a distancia.
//
// Los datos de cobro NO están escritos en el código: se leen de las variables de entorno
// de Render, porque son plata y pueden cambiar sin tocar el programa.
//   COMBI_ALIAS    (por defecto "turismo-wamani")
//   COMBI_CVU      (opcional: si no está, no se muestra el renglón)
//   COMBI_TITULAR  (opcional: a nombre de quién está la cuenta)
public static class CombiWeb
{
    private static string? Var(string n) =>
        Environment.GetEnvironmentVariable(n) is string v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public static string Alias => Var("COMBI_ALIAS") ?? "turismo-wamani";
    public static string? Cvu => Var("COMBI_CVU") ?? "0000003100051789373452";
    public static string? Titular => Var("COMBI_TITULAR") ?? "Maria Teresa de Lassaletta";

    // La cuenta está en Mercado Pago y a nombre de una persona, no de la agencia. Las dos
    // cosas se dicen de frente, antes de que transfiera: la sorpresa al pegar el alias es
    // lo que frena a alguien que está por mandar cien mil pesos.
    public const string Billetera = "Mercado Pago";

    // Cuántas horas se le guarda el lugar al que reservó y todavía no transfirió.
    public const int HorasParaPagar = 24;

    // Arriba de este número de lugares libres no se dice cuántos quedan: se dice
    // "lugares disponibles". Decir "quedan 17" no apura a nadie y encima avisa que la
    // combi está vacía. De diez para abajo el número sí trabaja a favor.
    public const int DesdeCuantosSeMuestra = 10;

    // Lo que manda el formulario de la página.
    public record PasajeroPost(string? nombre, string? dni, string? nacimiento);
    public record ReservaPost(int salidaId, int butacas, string? whatsapp, string? email,
        List<PasajeroPost>? pasajeros);

    // El número que ve el pasajero y que pone como referencia de la transferencia.
    public static string Referencia(int reservaId) => "WC-" + reservaId.ToString("0000");

    public class FechaWeb
    {
        public int SalidaId { get; set; }
        public DateTime Fecha { get; set; }
        public int Libres { get; set; }
        public string Texto { get; set; } = "";     // "sábado 23 de enero"
    }

    public class DestinoWeb
    {
        public int ExcursionId { get; set; }
        public string Titulo { get; set; } = "";    // lo que más se busca: "Las Yungas"
        public string Lugar { get; set; } = "";     // el nombre propio: "San Francisco"
        public decimal Precio { get; set; }
        public string Foto { get; set; } = "";
        public string Bajada { get; set; } = "";
        public List<FechaWeb> Fechas { get; set; } = new();
    }

    // CÓMO SE LLAMA CADA COMBI EN LA WEB.
    //
    // En el sistema la excursión se llama "Combi · San Francisco (en el día)", que es como
    // la necesita el operativo. Afuera no sirve: la gente busca "excursión a las Yungas",
    // no "San Francisco". Así que arriba va el nombre que se busca y abajo, chico, el
    // nombre propio del lugar. Se empareja por una palabra del nombre de la excursión.
    //
    // Si mañana se agrega una combi nueva y no está acá, no se rompe nada: se muestra con
    // el nombre de la excursión sin el "Combi · " adelante.
    private static readonly (string Palabra, string Titulo, string Lugar)[] Nombres = new[]
    {
        ("Salinas",       "Salinas Grandes",       "Purmamarca y Cuesta de Lipán"),
        ("San Francisco", "Las Yungas",            "San Francisco"),
        ("Hornocal",      "Quebrada de Humahuaca", "Hornocal y Humahuaca"),
        ("Inca Cueva",    "Inca Cueva",            "Quebrada y Puna"),
        ("Iruya",         "Iruya",                 "Pueblo entre cerros"),
    };

    public static (string Titulo, string Lugar) ComoSeLlama(string nombreExcursion)
    {
        foreach (var n in Nombres)
            if (nombreExcursion.Contains(n.Palabra, StringComparison.OrdinalIgnoreCase))
                return (n.Titulo, n.Lugar);

        var limpio = nombreExcursion;
        var corte = limpio.IndexOf('·');
        if (corte >= 0 && corte + 1 < limpio.Length) limpio = limpio.Substring(corte + 1);
        return (limpio.Trim(), "");
    }

    private static string Esc(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
    private static string Pesos(decimal n) => "$" + n.ToString("N0", new System.Globalization.CultureInfo("es-AR"));

    public static string FechaLarga(DateTime f)
    {
        var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
        var dia = ci.DateTimeFormat.GetDayName(f.DayOfWeek);
        var mes = ci.DateTimeFormat.GetMonthName(f.Month);
        return $"{dia} {f.Day} de {mes}";
    }

    public static string TextoCupo(int libres) =>
        libres > DesdeCuantosSeMuestra
            ? "lugares disponibles"
            : (libres == 1 ? "queda 1 lugar" : $"quedan {libres} lugares");

    // ───────────────────────────────────────────────────────────────────
    //  LO QUE SE PUBLICA, SACADO DE LA GRILLA
    //
    //  Una reserva es de esta salida si es de la misma excursión y arranca el mismo día.
    //  Es la definición de salida que usa TODO el sistema (ver Pages/Combi/Index y
    //  Pages/Salidas): no hay una segunda cuenta de butacas.
    // ───────────────────────────────────────────────────────────────────
    public static int ButacasVendidas(Data.AppDbContext db, int excursionId, DateTime fecha) =>
        db.Reservas
          .Where(r => r.ExcursionId == excursionId && r.FechaDesde.Date == fecha.Date)
          .Sum(r => (int?)r.CantidadPersonas) ?? 0;

    public static int ButacasLibres(Data.AppDbContext db, SalidaCombi s) =>
        Math.Max(0, s.Butacas - ButacasVendidas(db, s.ExcursionId, s.Fecha));

    public static List<DestinoWeb> Armar(Data.AppDbContext db)
    {
        var hoy = DateTime.Today;

        // Sólo lo que se puede vender: fechas de hoy en adelante y que no estén canceladas.
        var salidas = db.SalidasCombi
            .Where(s => s.Estado != SalidaCombi.EstadoCancelada && s.Fecha >= hoy)
            .OrderBy(s => s.Fecha)
            .ToList();
        if (salidas.Count == 0) return new();

        var ids = salidas.Select(s => s.ExcursionId).Distinct().ToList();
        var excursiones = db.Excursiones
            .Where(e => ids.Contains(e.Id) && e.Activa)
            .ToDictionary(e => e.Id);

        var destinos = new List<DestinoWeb>();
        foreach (var s in salidas)
        {
            if (!excursiones.TryGetValue(s.ExcursionId, out var exc)) continue;

            var libres = ButacasLibres(db, s);
            if (libres <= 0) continue;   // llena: no se ofrece

            var d = destinos.FirstOrDefault(x => x.ExcursionId == exc.Id);
            if (d is null)
            {
                var (titulo, lugar) = ComoSeLlama(exc.Nombre);
                d = new DestinoWeb
                {
                    ExcursionId = exc.Id,
                    Titulo = titulo,
                    Lugar = lugar,
                    Precio = exc.PrecioPorPersona,
                    Bajada = (exc.GuiaBreve ?? "").Replace("\r", " ").Replace("\n", " ").Trim()
                };
                destinos.Add(d);
            }

            d.Fechas.Add(new FechaWeb
            {
                SalidaId = s.Id,
                Fecha = s.Fecha,
                Libres = libres,
                Texto = FechaLarga(s.Fecha)
            });
        }

        // El destino que sale antes, primero: es el que más apura.
        return destinos.OrderBy(d => d.Fechas.Min(f => f.Fecha)).ToList();
    }

    // ───────────────────────────────────────────────────────────────────
    //  LA PÁGINA
    // ───────────────────────────────────────────────────────────────────
    public static string Pagina(List<DestinoWeb> destinos, string whatsapp)
    {
        var sb = new StringBuilder();

        var datosJson = "[" + string.Join(",", destinos.Select(d =>
            "{" +
            $"\"id\":{d.ExcursionId}," +
            $"\"titulo\":{Json(d.Titulo)}," +
            $"\"lugar\":{Json(d.Lugar)}," +
            $"\"precio\":{d.Precio.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}," +
            $"\"bajada\":{Json(d.Bajada)}," +
            "\"fechas\":[" + string.Join(",", d.Fechas.Select(f =>
                "{" +
                $"\"id\":{f.SalidaId}," +
                $"\"txt\":{Json(f.Texto)}," +
                $"\"libres\":{f.Libres}" +
                "}")) + "]" +
            "}")) + "]";

        sb.Append("""
<!DOCTYPE html>
<html lang="es">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>La Combi de Wamani · Excursiones regulares desde Jujuy</title>
<meta name="description" content="Salidas regulares los sábados desde San Salvador de Jujuy a Salinas Grandes, las Yungas y la Quebrada de Humahuaca. Reservá tu butaca online: traslados, guía, kit de viaje, agua y seguro incluidos.">
<link rel="canonical" href="https://wamaniturismo.com/la-combi/">
<meta name="robots" content="index,follow">
<meta property="og:type" content="website">
<meta property="og:title" content="La Combi de Wamani">
<meta property="og:description" content="Salidas regulares los sábados desde San Salvador de Jujuy. Reservá tu butaca online.">
<meta property="og:url" content="https://wamaniturismo.com/la-combi/">
<meta property="og:site_name" content="Wamani Turismo">
<meta property="og:locale" content="es_AR">
<!-- LA PORTADA DEL LINK (lo que se ve al compartirlo por WhatsApp o Facebook).
     Sin esta etiqueta, WhatsApp agarraba la primera imagen del código, que es el logo
     del encabezado, y como el recuadro es casi cuadrado lo cortaba al medio: se leía
     "WAMAN" y abajo asomaba la combi. Esta es una pieza hecha a propósito, de
     1200x630, que es la medida que usan WhatsApp, Facebook e Instagram.
     OJO: las dos redes guardan la vista previa en caché varios días. Si se cambia el
     dibujo hay que cambiarle TAMBIÉN el nombre al archivo (og-la-combi-2.jpg y acá),
     porque si no se sigue viendo el viejo. -->
<meta property="og:image" content="https://wamaniturismo.com/web/img/og-la-combi.jpg">
<meta property="og:image:secure_url" content="https://wamaniturismo.com/web/img/og-la-combi.jpg">
<meta property="og:image:type" content="image/jpeg">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta property="og:image:alt" content="La Combi de Wamani: el camino a la Quebrada de Humahuaca visto desde adentro de la combi">
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="La Combi de Wamani">
<meta name="twitter:description" content="Salidas regulares los sábados desde San Salvador de Jujuy. Reservá tu butaca online.">
<meta name="twitter:image" content="https://wamaniturismo.com/web/img/og-la-combi.jpg">
<link rel="icon" href="/logo/wamani-icono-192.png">
<link rel="preload" href="/fonts/wamani-titulo.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="/fonts/wamani-texto-400.woff2" as="font" type="font/woff2" crossorigin>
<!-- El mismo Analytics de la portada. Sin esto la página no existe para Google: no se
     ve de dónde viene la gente ni cuántos llegan hasta el final, que es justo lo que
     hay que medir cuando se le ponga plata de publicidad. -->
<script async src="https://www.googletagmanager.com/gtag/js?id=G-X04DXRSG6H"></script>
<script>
  window.dataLayer = window.dataLayer || [];
  function gtag(){dataLayer.push(arguments);}
  gtag('js', new Date());
  gtag('config', 'G-X04DXRSG6H');
</script>
<style>
@font-face{font-family:"Wamani Titulo";src:url(/fonts/wamani-titulo.woff2) format("woff2");font-display:swap}
@font-face{font-family:"Wamani Texto";src:url(/fonts/wamani-texto-300.woff2) format("woff2");font-weight:300;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url(/fonts/wamani-texto-400.woff2) format("woff2");font-weight:400;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url(/fonts/wamani-texto-700.woff2) format("woff2");font-weight:700;font-display:swap}
:root{
  --crema:#efe5d6;--papel:#f8f2e8;--tinta:#2a211a;--tenue:#7a6a5a;--linea:#ddd0bb;
  --naranja:#df903e;--coral:#c44a2f;--verde:#5c784d;--marron:#b08f70;--puna:#33304a;
  --titulo:"Wamani Titulo",Impact,"Arial Narrow",sans-serif;
  --texto:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;
}
*{box-sizing:border-box}
body{margin:0;background:var(--crema);color:var(--tinta);font-family:var(--texto);
  font-size:17px;line-height:1.6;-webkit-font-smoothing:antialiased}
.wrap{max-width:1140px;margin:0 auto;padding-left:max(16px,env(safe-area-inset-left,0px));
  padding-right:max(16px,env(safe-area-inset-right,0px))}
h1,h2,.zona,.monto{font-family:var(--titulo);text-transform:uppercase;font-weight:400;
  line-height:1.22;letter-spacing:.01em;transform:scaleX(.75);transform-origin:left center;
  margin:0;width:133.34%}
h1{font-size:clamp(42px,9vw,64px)}
h2{font-size:clamp(40px,7vw,48px)}
h3{font-family:var(--texto);font-weight:700;font-size:17px;margin:0 0 .3rem}
p{margin:.4rem 0}
.sub{color:var(--tenue);font-size:16px;margin:.5rem 0 0;max-width:54ch}
.sm{font-size:14px;color:var(--tenue)}.xs{font-size:13px;color:var(--tenue)}
.eti{font-weight:700;font-size:11px;letter-spacing:.16em;text-transform:uppercase;
  color:var(--naranja);margin:0 0 10px}
/* La misma barra de la portada: fondo verde oscuro, logo de 44 px y pegada arriba.
   Sobre el crema el logo se perdía (es claro, está hecho para fondo oscuro). */
.menu{position:sticky;top:0;z-index:40;background:rgba(15,22,19,.92);
  -webkit-backdrop-filter:blur(10px);backdrop-filter:blur(10px);
  border-bottom:1px solid rgba(216,192,150,.18)}
.menu .wrap{display:flex;align-items:center;gap:10px;padding-block:.7rem}
.menu .logo{flex:0 0 auto;display:block;margin-right:auto}
.menu .logo img{height:44px;width:auto;display:block}
/* Los enlaces repartidos a lo ancho en vez de amontonados a un costado. */
.menu nav{display:flex;align-items:center;flex:1;justify-content:space-evenly;flex-wrap:wrap}
.btn-agencia{
  display:inline-flex;align-items:center;gap:7px;flex:none;border-radius:999px;
  border:1.5px solid rgba(216,192,150,.5);color:#d8c096;background:transparent;
  padding:.5rem 1rem;font-family:inherit;font-weight:700;font-size:.85rem;cursor:pointer;
  white-space:nowrap}
.btn-agencia:hover{background:rgba(216,192,150,.2);color:#f3e7cd}
.btn-agencia svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.7;
  stroke-linecap:round;stroke-linejoin:round}
@media (max-width:760px){.btn-agencia{display:none}}
.menu a{color:#fff;opacity:.82;text-decoration:none;font-size:.88rem;font-weight:700;
  margin:0 .45rem;white-space:nowrap;transition:opacity .2s,color .2s}
.menu a:hover{opacity:1;color:var(--naranja)}
.menu a.on{color:var(--naranja);opacity:1}
@media (max-width:760px){.menu nav{display:none}}
.mas{position:relative;display:flex;align-items:center}
.mas-btn{display:inline-flex;align-items:center;gap:4px;background:none;border:none;cursor:pointer;
  color:#fff;opacity:.82;font-family:inherit;font-weight:700;font-size:.88rem;
  margin:0 .45rem;padding:0;white-space:nowrap}
.mas-btn:hover{opacity:1;color:var(--naranja)}
.mas-btn svg{width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2.2;
  stroke-linecap:round;stroke-linejoin:round;transition:transform .2s}
.mas.abierto .mas-btn svg{transform:rotate(180deg)}
.mas-lista{display:none;position:absolute;top:calc(100% + 14px);right:0;z-index:60;
  flex-direction:column;min-width:160px;padding:6px;background:#101915;
  border:1px solid rgba(216,192,150,.25);border-radius:12px;box-shadow:0 12px 30px rgba(0,0,0,.5)}
.mas.abierto .mas-lista{display:flex}
.mas-lista a{margin:0;padding:.5rem .8rem;border-radius:8px}
.mas-lista a:hover{background:rgba(216,192,150,.12)}
/* El logo arriba, sobre el cielo, que es la única parte de la foto donde no tapa nada.
   El título y la bajada abajo y a la izquierda: el medio queda libre para los cerros. */
.hero{position:relative;min-height:clamp(440px,64vw,600px);display:flex;align-items:stretch;
  overflow:hidden;background:var(--puna)}
.hero img.bg{position:absolute;inset:0;width:100%;height:100%;object-fit:cover;object-position:50% 42%}
.hero .velo{position:absolute;inset:0;
  background:linear-gradient(180deg,rgba(18,14,10,.22) 0%,rgba(18,14,10,.06) 32%,rgba(18,14,10,.84) 100%)}
.hero .wrap{position:relative;width:100%;display:flex;flex-direction:column;
  justify-content:space-between;padding-block:22px 30px}
.hero img.logo{width:150px;display:block;margin:0 auto}
.hero .texto{max-width:30ch}
.hero h1{color:#fdf6ea}
/* El texto pegado a la izquierda y angosto: así el medio de la foto queda despejado
   y se ve el paisaje, que es lo que vende. */
.hero .sub{color:#efe2cf;max-width:38ch}
.eti{display:flex;align-items:center;gap:10px}
/* La misma combi roja del tríptico, recortada del original. */
.ico-combi{width:34px;height:auto;flex:none}
.pant .wrap{padding-block:30px 48px}
.volver{background:none;border:0;color:var(--coral);font:inherit;font-size:15px;padding:0;
  cursor:pointer;margin-bottom:12px}
.volver:hover{text-decoration:underline}
.enc{border-bottom:2px solid var(--naranja);padding-bottom:16px;margin-bottom:22px}
.cards{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:18px}
@media (max-width:620px){.cards{grid-template-columns:1fr}}
.card{position:relative;display:block;width:100%;text-align:left;padding:0;cursor:pointer;
  background:var(--marron);border:1px solid var(--linea);border-radius:4px;overflow:hidden;
  aspect-ratio:1;font-family:var(--texto);color:#fdf6ea}
.card img{position:absolute;inset:0;width:100%;height:100%;object-fit:cover;transition:transform .3s ease}
.card .velo{position:absolute;inset:0;
  background:linear-gradient(180deg,rgba(18,14,10,0) 46%,rgba(18,14,10,.9) 100%)}
.card .cuerpo{position:absolute;left:14px;right:14px;bottom:12px}
.card .zona{display:block;font-size:40px;color:#fdf6ea;margin-bottom:2px}
.card .lugar{display:block;font-size:13px;letter-spacing:.04em;text-transform:uppercase;
  color:#f0d9b4;margin-bottom:7px}
.card .precio{font-weight:700;font-size:19px}
.card .prov{font-size:12px;opacity:.85;display:block}
/* EL PRECIO ARRIBA A LA IZQUIERDA.
   Antes iba abajo, chiquito y blanco sobre la foto: Analytics mostro que 7 de cada 10 se
   iban de esta pantalla sin abrir ningun destino. Ahora va en una pastilla dorada sobre la
   esquina, que es lo primero que se ve y se lee sobre cualquier foto (cielo, atardecer o
   cerro colorado). Dorada y no coral, para no pelearse con el boton "Reservar". */
.card .tag{position:absolute;top:12px;left:12px;z-index:2;display:flex;align-items:baseline;gap:7px;
  background:var(--naranja);color:#2a211a;border-radius:999px;padding:8px 16px;
  font-weight:700;font-size:20px;line-height:1;box-shadow:0 3px 14px rgba(26,21,16,.4)}
.card .tag i{font-style:normal;font-weight:700;font-size:10.5px;letter-spacing:.09em;
  text-transform:uppercase;opacity:.78}
@media (max-width:620px){.card .tag{font-size:22px}}
.chips{display:flex;gap:5px;flex-wrap:wrap;margin-top:7px}
.chip{font-size:12px;border:1px solid rgba(253,246,234,.45);border-radius:3px;padding:1px 7px;color:#fdf6ea}
.card .ver{display:flex;align-items:center;justify-content:center;gap:6px;margin-top:10px;
  background:var(--coral);color:#fff6ee;font-weight:700;font-size:14px;padding:7px 12px;
  border-radius:3px;transition:background .2s ease}
.card:hover .ver,.card:focus-visible .ver{background:#a93d26}
.card:hover img,.card:focus-visible img{transform:scale(1.04)}
.card:hover{border-color:var(--coral)}
.card:focus-visible{outline:3px solid var(--naranja);outline-offset:2px}
.tira{margin-top:14px;border:1px solid var(--linea);border-radius:4px;background:var(--papel);
  padding:14px 18px;display:flex;gap:14px;align-items:center;justify-content:space-between;flex-wrap:wrap}
.btn{font-family:var(--texto);font-weight:700;font-size:16px;padding:13px 22px;border-radius:3px;
  border:2px solid var(--coral);background:var(--coral);color:#fff6ee;cursor:pointer}
.btn:hover{background:#a93d26;border-color:#a93d26}
.btn.sec{background:transparent;color:var(--coral)}
.btn.chico{font-size:15px;padding:9px 16px}
.btn:disabled{opacity:.45;cursor:not-allowed}
.fila{background:var(--papel);border:1px solid var(--linea);border-radius:3px;padding:14px 16px;
  display:flex;gap:14px;align-items:center;justify-content:space-between;flex-wrap:wrap}
.fila+.fila{margin-top:10px}
.fecha{font-weight:700;font-size:17px}
.cupo{font-size:14px;color:var(--tenue)}
.cupo.poco{color:var(--coral);font-weight:700}
.acciones{display:flex;gap:12px;align-items:center;flex-wrap:wrap;margin-top:22px}
.acciones .btn{flex:1;min-width:210px}
.caja{background:var(--papel);border:1px solid var(--linea);border-radius:4px;padding:20px}
.contador{display:flex;align-items:center;gap:18px}
.redondo{width:46px;height:46px;border-radius:50%;border:2px solid var(--linea);background:transparent;
  color:var(--tinta);font-size:24px;line-height:1;cursor:pointer;font-family:var(--texto)}
.redondo:hover:not(:disabled){border-color:var(--coral);color:var(--coral)}
.num{font-weight:700;font-size:30px;min-width:34px;text-align:center;font-variant-numeric:tabular-nums}
.total{display:flex;justify-content:space-between;align-items:center;margin-top:18px;
  padding-top:16px;border-top:1px solid var(--linea)}
.monto{font-size:44px;color:var(--coral);transform-origin:right center;width:auto;text-align:right}
.grupo{border-top:1px solid var(--linea);margin-top:20px;padding-top:18px}
.grupo:first-of-type{border-top:0;margin-top:0;padding-top:0}
.campos{display:grid;grid-template-columns:repeat(auto-fit,minmax(155px,1fr));gap:12px}
label{display:block;font-size:13.5px;color:var(--tenue);margin-bottom:4px}
input[type=text]{width:100%;min-width:0;font-family:var(--texto);font-size:16px;padding:11px 12px;
  border:1px solid var(--linea);border-radius:3px;background:var(--crema);color:var(--tinta)}
input[type=text]:focus{outline:2px solid var(--naranja);outline-offset:1px}
input.mal{border-color:var(--coral);background:rgba(196,74,47,.06)}
.error{color:var(--coral);font-size:14px;font-weight:700;margin:.7rem 0 0}
.acepto{display:flex;gap:9px;align-items:flex-start;margin-top:20px;font-size:12.5px;color:var(--tenue)}
.acepto input{margin-top:3px;accent-color:var(--coral);width:16px;height:16px}
.acepto a{color:var(--coral)}
.ok{background:var(--papel);border:1px solid var(--linea);border-left:5px solid var(--verde);
  border-radius:0 4px 4px 0;padding:20px}
.aviso{background:rgba(223,144,62,.16);border-radius:3px;padding:12px 14px;margin:14px 0;font-size:15px}
.datos{background:var(--crema);border:1px solid var(--linea);border-radius:3px;padding:15px 17px;margin-top:14px}
.datos dl{margin:0;display:grid;grid-template-columns:auto 1fr;gap:6px 16px;font-size:15px}
.datos dt{color:var(--tenue)}.datos dd{margin:0;text-align:right;font-variant-numeric:tabular-nums}
.pie{margin-top:14px;padding-top:11px;border-top:1px solid var(--linea);font-size:12px;color:var(--tenue)}
.billetera{margin:0 0 10px}
.mp{display:inline-flex;align-items:center;gap:6px;background:#00b1ea;color:#fff;
  font-weight:700;font-size:12.5px;padding:4px 11px 4px 7px;border-radius:999px}
.mp svg{width:24px;height:16px}
/* El logo va sobre verde oscuro, no sobre el crema: es claro y sobre el fondo del
   papel desaparecía. */
.firma{margin-top:46px;background:#13201b;border-radius:4px;padding:26px 20px;text-align:center}
.firma img{width:140px}
.firma p{margin:10px 0 0;font-size:12.5px;color:#bcae99}
.flota{position:fixed;z-index:20;right:calc(16px + env(safe-area-inset-right,0px));
  bottom:calc(18px + env(safe-area-inset-bottom,0px));display:flex;align-items:center;gap:10px}
.flota .globo{background:var(--papel);border:1px solid var(--linea);border-radius:999px;
  padding:7px 14px;font-size:13px;color:var(--tinta);box-shadow:0 2px 10px rgba(26,21,16,.14)}
@media (max-width:560px){.flota .globo{display:none}}
.wa{width:54px;height:54px;padding:0;display:inline-flex;align-items:center;justify-content:center;
  color:#fff6ee;background:var(--verde);border:0;border-radius:50%;cursor:pointer;
  box-shadow:0 3px 14px rgba(26,21,16,.3)}
.wa:hover{background:#48603c}
.wa svg{width:28px;height:28px;fill:currentColor}
dialog{border:1px solid var(--linea);border-radius:4px;background:var(--papel);color:var(--tinta);
  max-width:640px;width:calc(100% - 32px);padding:26px;font-size:15.5px;font-family:var(--texto)}
dialog::backdrop{background:rgba(26,21,16,.66)}
dialog h3{margin-top:18px;color:var(--coral)}
dialog h3:first-of-type{margin-top:0}
dialog ul{margin:.4rem 0;padding-left:20px}
.vacio{background:var(--papel);border:1px solid var(--linea);border-radius:4px;padding:26px;text-align:center}
/* ---- INFORMACIÓN DE LA EXCURSIÓN (nuevo) ---- */
#f-info{margin-top:42px}
#f-info .intro{font-size:1.06rem;line-height:1.65;margin:0 0 20px}
#f-info .datos{display:flex;flex-wrap:wrap;gap:0;margin:0 0 22px;padding:0;border:0;
  border-top:1px solid var(--linea);border-bottom:1px solid var(--linea)}
#f-info .datos div{flex:0 0 auto;padding:10px 26px 10px 0;margin-right:26px;
  border-right:1px solid var(--linea);display:flex;align-items:baseline;gap:9px}
#f-info .datos div:last-child{border-right:0;margin-right:0;padding-right:0}
#f-info .datos dt{font-family:var(--texto);font-weight:700;font-size:.74rem;letter-spacing:.1em;
  text-transform:uppercase;color:var(--tenue);margin:0}
#f-info .datos dd{margin:0;font-weight:600}
#f-info .enc-box{border:1px solid var(--linea);border-left:4px solid var(--naranja);
  border-radius:3px;background:var(--papel);padding:16px 20px;margin:0 0 30px}
#f-info .enc-h{display:flex;flex-wrap:wrap;align-items:baseline;gap:10px}
#f-info .enc-h .pin{width:9px;height:9px;border-radius:50%;background:var(--naranja);
  box-shadow:0 0 0 4px rgba(223,144,62,.22);align-self:center;flex:none}
#f-info .enc-t{font-family:var(--texto);font-weight:700;font-size:.78rem;letter-spacing:.1em;
  text-transform:uppercase;color:var(--tenue)}
#f-info .enc-l{font-family:var(--texto);font-weight:700;font-size:1.06rem;letter-spacing:0;color:var(--tinta)}
#f-info .enc-hr{font-weight:700;color:var(--coral)}
#f-info .enc-hr:before{content:"· ";color:var(--tenue);font-weight:400}
#f-info .enc-p{margin:8px 0 0;line-height:1.6;color:var(--tinta)}
#f-info .kitx{font-family:var(--titulo);font-weight:400;letter-spacing:.03em;
  font-size:1.06em;color:var(--coral)}
#f-info h3{font-family:var(--texto);font-weight:700;font-size:1.22rem;letter-spacing:.01em;margin:0 0 14px;color:var(--tinta);display:flex;align-items:center;gap:10px}
#f-info h3:after{content:"";flex:1;height:1px;background:var(--linea)}
#f-info .cols{display:grid;grid-template-columns:1.35fr 1fr;gap:34px;align-items:start}
#f-info .ruta{list-style:none;margin:0;padding:0}
#f-info .ruta li{position:relative;padding:0 0 18px 26px;border-left:2px solid var(--linea)}
#f-info .ruta li:last-child{border-left-color:transparent;padding-bottom:0}
#f-info .ruta li:before{content:"";position:absolute;left:-7px;top:5px;width:12px;height:12px;
  border-radius:50%;background:var(--crema);border:2px solid var(--naranja)}
#f-info .ruta b{display:block;font-size:1.02rem}
#f-info .ruta span{color:var(--tenue);line-height:1.55;display:block;margin-top:2px}
#f-info .cierre{margin:4px 0 0 26px;color:var(--tenue);font-style:italic}
#f-info .bloques{display:grid;gap:14px}
#f-info .bq{background:var(--papel);border:1px solid var(--linea);border-radius:3px;padding:16px 18px}
#f-info .bq h4{font-family:var(--texto);font-weight:700;font-size:.86rem;letter-spacing:.1em;text-transform:uppercase;margin:0 0 10px}
#f-info .bq ul{margin:0;padding-left:18px}
#f-info .bq li{margin-bottom:5px;line-height:1.5}
#f-info .bq.si h4{color:var(--verde)}
#f-info .bq.no h4{color:var(--coral)}
#f-info .bq p{margin:0;line-height:1.55}
#f-info .nota{margin-top:22px;padding:12px 16px;background:#fff;border:1px dashed var(--linea);
  border-radius:3px;font-weight:600}
@media (max-width:860px){#f-info .cols{grid-template-columns:1fr;gap:26px}}
</style>
</head>
<body>

<div class="menu"><div class="wrap">
  <a class="logo" href="/"><img src="/web/img/logo-completo.webp" alt="Wamani Turismo"></a>
  <nav aria-label="Navegación principal">
    <a href="/#experiencias">Experiencias</a>
    <a class="on" href="/la-combi/">La Combi</a>
    <a href="/#mapa">Mapa</a>
    <a href="/blog/">Blog</a>
    <a href="/#porque">Quiénes somos</a>
    <div class="mas">
      <button type="button" class="mas-btn" aria-expanded="false"
              onclick="var m=this.closest('.mas');var a=m.classList.toggle('abierto');this.setAttribute('aria-expanded',a)">
        Más <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6 9l6 6 6-6"/></svg>
      </button>
      <div class="mas-lista">
        <a href="/#videos">Videos</a>
        <a href="/#contacto">Contacto</a>
        <a href="/receptivo/">Receptivo</a>
      </div>
    </div>
  </nav>
  <button type="button" class="btn-agencia" id="btn-agencia">
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <rect x="3" y="7.5" width="18" height="12" rx="2"/><path d="M9 7.5V5.5h6v2"/><path d="M3 12.5h18"/>
    </svg>
    Soy agencia
  </button>
</div></div>

<section class="pant" id="p-destinos">
  <div class="hero">
    <img class="bg" src="/web/img/combi-hero.jpg" alt="Vista desde adentro de la combi, camino a la Quebrada">
    <div class="velo"></div>
    <div class="wrap">
      <img class="logo" src="/web/img/logo-completo.webp" alt="Wamani Turismo">
      <div class="texto">
        <h1>La Combi<br>de Wamani</h1>
        <p class="sub">Salidas regulares los sábados desde San Salvador de Jujuy. Incluye traslados, guía, kit de viaje Wamani, agua y seguro de viaje.</p>
      </div>
    </div>
  </div>
  <div class="wrap" style="padding-block:30px 48px">
    <p class="eti">
      <img class="ico-combi" src="/web/img/combi-icono.png" alt="" width="34" height="31">
      Elegí tu destino y reservá directo</p>
    <div class="cards" id="lista-destinos"></div>
    <div class="tira">
      <div style="flex:1;min-width:220px">
        <h3 style="margin:0">¿Viajás en grupo o buscás otra fecha?</h3>
        <p class="sm" style="margin:2px 0 0">Armamos la salida para ustedes solos, el día que quieran.</p>
      </div>
      <button class="btn chico sec" id="tira-wa">Escribinos</button>
    </div>
    <div class="firma"><img src="/web/img/logo-completo.webp" alt="Wamani Turismo"><p>Excursiones y travesías en Jujuy · San Salvador de Jujuy</p></div>
  </div>
</section>

<section class="pant" id="p-fechas" hidden><div class="wrap">
  <div class="enc">
    <button class="volver" id="f-volver">← Todos los destinos</button>
    <h2 id="f-titulo"></h2>
    <p class="sub" id="f-bajada"></p>
  </div>
  <p class="eti">Fechas de salida</p>
  <div id="f-lista"></div>
  <div id="f-info"></div>
</div></section>

<section class="pant" id="p-butacas" hidden><div class="wrap">
  <div class="enc">
    <button class="volver" id="b-volver">← Otras fechas</button>
    <h2 id="b-titulo"></h2>
    <p class="sub" id="b-bajada"></p>
  </div>
  <div class="caja">
    <div class="contador">
      <div style="flex:1;min-width:150px"><h3>¿Cuántas butacas?</h3><p class="xs" style="margin:0" id="b-cupo"></p></div>
      <button class="redondo" id="b-menos" aria-label="Quitar una butaca">−</button>
      <span class="num" id="b-num">1</span>
      <button class="redondo" id="b-mas" aria-label="Agregar una butaca">+</button>
    </div>
    <div class="total"><span class="sm" id="b-cuenta"></span><span class="monto" id="b-total"></span></div>
  </div>
  <div class="acciones"><button class="btn" id="b-seguir">Reservar mi lugar</button></div>
</div></section>

<section class="pant" id="p-datos" hidden><div class="wrap">
  <div class="enc">
    <button class="volver" id="d-volver">← Cambiar butacas</button>
    <h2>Tus datos</h2>
    <p class="sub" id="d-bajada"></p>
  </div>
  <div class="caja">
    <div id="d-pasajeros"></div>
    <div class="grupo">
      <p class="eti">Contacto</p>
      <div class="campos">
        <div><label for="c-wa">WhatsApp</label><input type="text" id="c-wa" placeholder="+54 388 415 2290"></div>
        <div><label for="c-mail">Mail</label><input type="text" id="c-mail" placeholder="nombre@mail.com"></div>
      </div>
    </div>
    <p class="acepto"><input type="checkbox" id="d-acepto"><label for="d-acepto" style="margin:0;font-size:12.5px">Leí y acepto las <a href="#" id="ver-cond">condiciones de reserva y cancelación</a></label></p>
    <p class="error" id="d-error" hidden></p>
  </div>
  <div class="acciones"><button class="btn" id="d-confirmar">Confirmar reserva</button></div>
</div></section>

<section class="pant" id="p-listo" hidden><div class="wrap">
  <div class="enc">
    <h2>Tu lugar<br>está guardado</h2>
    <p class="sub" id="l-resumen"></p>
  </div>
  <div class="ok">
    <div class="aviso" id="l-reloj"></div>
    <h3 id="l-monto"></h3>
    <div class="datos">
      <p class="billetera"><span class="mp">
        <svg viewBox="0 0 24 16" aria-hidden="true"><ellipse cx="12" cy="8" rx="11.2" ry="7.2" fill="#fff"/><path d="M5.6 8.6c1.3-.5 2.2-1.6 3.4-2.3 1.1-.6 2.3-.5 3.4.1l2.6 1.5c.5.3.4 1-.2 1.1l-1.5.2.9.7c.4.3.2 1-.3 1l-.9.1.5.4c.4.3.2.9-.3 1l-1.2.1c-.6 0-1.1-.1-1.6-.4l-1.7-1-1.9.5c-.6.2-1.2-.1-1.4-.7l-.3-1c-.1-.5.1-1 .5-1.3z" fill="#00b1ea"/></svg>
        Mercado Pago</span></p>
      <dl id="l-datos"></dl>
      <p class="pie">Wamani Turismo · San Salvador de Jujuy · Poné el número de reserva como referencia de la transferencia.</p>
    </div>
    <p class="sm" style="margin-top:14px">Te mandamos este mismo detalle por mail. Cuando veamos la transferencia te llega la confirmación.</p>
  </div>
  <div class="acciones"><button class="btn sec chico" data-ir="p-destinos" style="flex:none;min-width:0">Volver al inicio</button></div>
  <div class="firma"><img src="/web/img/logo-completo.webp" alt="Wamani Turismo"><p>Excursiones y travesías en Jujuy · San Salvador de Jujuy</p></div>
</div></section>

<div class="flota">
  <span class="globo">¿Necesitás asesoramiento?</span>
  <button class="wa" id="wa-flota" aria-label="Escribirnos por WhatsApp">
    <svg viewBox="0 0 24 24"><path d="M.06 24l1.69-6.16A11.87 11.87 0 010 11.9C0 5.33 5.34 0 11.9 0a11.82 11.82 0 018.41 3.49A11.82 11.82 0 0123.8 11.9c0 6.56-5.34 11.9-11.9 11.9a11.9 11.9 0 01-5.69-1.45L.06 24zm6.6-3.8c1.68 1 3.28 1.6 5.24 1.6 5.45 0 9.9-4.43 9.9-9.89A9.9 9.9 0 0011.9 2a9.9 9.9 0 00-9.9 9.9c0 2.05.6 3.58 1.6 5.18l-1 3.65 3.76-1a.98.98 0 01.3.47zm11.19-5.5c-.07-.12-.27-.2-.57-.35-.3-.15-1.76-.87-2.03-.97-.27-.1-.47-.15-.67.15-.2.3-.77.96-.94 1.16-.17.2-.35.22-.65.07a8.1 8.1 0 01-2.39-1.47 8.98 8.98 0 01-1.65-2.06c-.17-.3-.02-.46.13-.6.14-.14.3-.36.45-.53.16-.18.2-.3.3-.5.1-.21.05-.38-.02-.53-.08-.15-.67-1.6-.92-2.2-.24-.58-.49-.5-.67-.51h-.57c-.2 0-.52.07-.8.37-.26.3-1.03 1.01-1.03 2.47 0 1.45 1.06 2.86 1.21 3.06.15.2 2.08 3.18 5.05 4.46.7.3 1.25.48 1.68.62.7.22 1.35.19 1.86.12.57-.09 1.75-.72 2-1.41.25-.7.25-1.29.17-1.41z"/></svg>
  </button>
</div>

<dialog id="cond">
  <h2 style="font-size:40px;margin-bottom:14px">Condiciones</h2>
  <h3>Cómo se reserva</h3>
  <p>Al completar el formulario, tu lugar queda reservado durante 24 horas. Dentro de ese plazo, tenés que realizar la transferencia por el importe total. Si no recibimos el pago dentro de ese período, el lugar vuelve a quedar disponible.</p>
  <p>Una vez acreditado y verificado el pago, te enviamos por mail la confirmación con tu número de reserva. Ese será el único comprobante válido.</p>
  <h3>Datos de los pasajeros</h3>
  <p>El nombre completo, DNI y fecha de nacimiento de cada pasajero son obligatorios, ya que se utilizan para emitir el seguro. Sin estos datos, el pasajero no podrá realizar la excursión.</p>
  <h3>Si decidís cancelar tu reserva</h3>
  <p>Las cancelaciones no dan lugar a una devolución de dinero, sino a un crédito a favor válido por 2 meses, que podés utilizar para cualquier excursión o travesía de Wamani.</p>
  <ul>
    <li>Más de 7 días antes de la salida: crédito del 100% del importe abonado.</li>
    <li>Entre 7 días y 48 horas antes de la salida: crédito del 50% del importe abonado.</li>
    <li>Menos de 48 horas antes de la salida, o si no te presentás a la hora indicada: no corresponde crédito ni devolución.</li>
  </ul>
  <h3>Cambios</h3>
  <p>Podés cambiar de fecha una vez, sin cargo, hasta una semana antes de la salida, sujeto a disponibilidad. Y podés cederle tu lugar a otra persona hasta 24 horas antes, sin costo, avisándonos sus datos para el seguro.</p>
  <h3>Horarios</h3>
  <p>Se recomienda estar en el punto de encuentro 15 minutos antes. El vehículo sale a horario: la demora de un pasajero no retrasa la salida y no genera derecho a crédito ni devolución.</p>
  <h3>Clima y fuerza mayor</h3>
  <p>Si Wamani suspende la salida por clima, cortes de ruta o fuerza mayor, se reprograma sin cargo o se devuelve el 100% del importe, a tu elección.</p>
  <h3>Qué incluye</h3>
  <p>Traslados, guía, kit de viaje Wamani, agua y seguro de viaje. No incluye almuerzo ni entradas a sitios o museos. Todas las unidades que opera Wamani cuentan con la cobertura de pasajeros transportados que exige la habilitación de transporte.</p>
  <div style="margin-top:22px"><button class="btn chico" id="cond-cerrar">Cerrar</button></div>
</dialog>

<script>
""");

        sb.Append("var DESTINOS = ").Append(datosJson).Append(";\n");
        sb.Append("var WA = 'https://wa.me/").Append(Esc(whatsapp)).Append("?text=';\n");
        sb.Append("var ALIAS = ").Append(Json(Alias)).Append(";\n");
        sb.Append("var CVU = ").Append(Json(Cvu ?? "")).Append(";\n");
        sb.Append("var TITULAR = ").Append(Json(Titular ?? "")).Append(";\n");
        sb.Append("var HORAS = ").Append(HorasParaPagar).Append(";\n");
        sb.Append("var CORTE = ").Append(DesdeCuantosSeMuestra).Append(";\n");

        sb.Append("""

var est = { dest:null, fecha:null, butacas:1, ref:null };

/* Los pasos que importan, avisados a Analytics. Con esto se puede ver dónde se cae la
   gente: cuántos miran un destino, cuántos llegan al formulario y cuántos reservan.
   "reserva_combi" es el que después se marca como conversión en Google Ads. */
function medir(evento, datos){
  try { if (typeof gtag === 'function') gtag('event', evento, datos || {}); } catch (e) {}
}
function pesos(n){ return '$' + n.toLocaleString('es-AR'); }
function cupoTexto(l){ return l > CORTE ? 'lugares disponibles' : (l === 1 ? 'queda 1 lugar' : 'quedan ' + l + ' lugares'); }
/* EL BOTÓN "ATRÁS" DEL NAVEGADOR TIENE QUE FUNCIONAR.
   Las cinco pantallas son la misma página, así que para el navegador no hay nada a dónde
   volver: sin esto, el que entraba a Salinas y apretaba atrás se iba de la página entera.
   Cada pantalla deja una marca en el historial con el destino y la fecha que estaba
   mirando, y al volver se dibuja de nuevo esa misma pantalla. */
function mostrar(id){
  var ps = document.querySelectorAll('.pant');
  for (var i=0;i<ps.length;i++) ps[i].hidden = (ps[i].id !== id);
  window.scrollTo({ top:0, behavior:'smooth' });
}
function marca(id){
  return {
    p: id,
    d: est.dest ? est.dest.id : null,
    f: (est.dest && est.fecha) ? est.dest.fechas.indexOf(est.fecha) : -1,
    b: est.butacas
  };
}
function ir(id){
  mostrar(id);
  try { history.pushState(marca(id), '', id === 'p-destinos' ? location.pathname : '#' + id.slice(2)); }
  catch (e) { /* si el navegador no deja, se navega igual: sólo no queda en el historial */ }
}
window.addEventListener('popstate', function (ev){
  var s = ev.state;
  if (!s || !s.p || s.p === 'p-destinos'){ mostrar('p-destinos'); return; }
  if (s.d != null){
    var d = DESTINOS.filter(function (x){ return x.id == s.d; })[0];
    if (d) est.dest = d;
  }
  if (est.dest && s.f >= 0) est.fecha = est.dest.fechas[s.f];
  if (s.b) est.butacas = s.b;
  if (s.p === 'p-fechas' && est.dest){ pintarFechas(); mostrar('p-fechas'); }
  else if (s.p === 'p-butacas' && est.fecha){ pintarButacas(); mostrar('p-butacas'); }
  else if (s.p === 'p-datos' && est.fecha){ mostrar('p-datos'); }
  else mostrar('p-destinos');
});
try { history.replaceState({ p:'p-destinos' }, '', location.pathname); } catch (e) {}
/* ---- INFORMACIÓN DE CADA EXCURSIÓN (nuevo) ---- */
var INFO = {
27:{
 intro:'Una jornada para descubrir los paisajes más impactantes de Jujuy. Desde los cerros multicolores de la Quebrada de Humahuaca hasta la inmensidad blanca de Salinas Grandes, recorremos caminos de montaña, pueblos tradicionales y miradores panorámicos de la Puna.',
 datos:[['Duración','Aproximadamente 10 horas'],['Guía','En español']],
 ruta:[['Tilcara','Primera parada para desayunar y realizar una pausa antes del ascenso a la Puna.'],
  ['Purmamarca','Parada en el mirador del Cerro de los Siete Colores.'],
  ['Cuesta de Lipán','Recorrido panorámico por uno de los caminos de montaña más imponentes del norte argentino.'],
  ['Abra de Potrerillos (4.170 msnm)','Punto más alto del recorrido, con vistas espectaculares de la cordillera.'],
  ['Salinas Grandes','Tiempo libre para caminar por el salar, tomar fotografías y conocer los piletones de extracción y los Ojos del Salar (sujetos a temporada y condiciones climáticas).'],
  ['Purmamarca','Tiempo libre para almorzar, recorrer la feria artesanal o realizar la caminata opcional por el Paseo de los Colorados.']],
 cierre:'Regreso a San Salvador de Jujuy por la tarde.',
 si:['Traslado ida y vuelta en combi, con aire acondicionado y calefacción.','Wi-Fi a bordo.','Guía profesional en español durante todo el recorrido.','Coordinación y asistencia durante la excursión.','Seguro de pasajeros.','Paradas fotográficas en los principales miradores.','<b class="kitx">Kit de Wamani</b> para cada pasajero.'],
 no:['Almuerzo.','Entradas a los Ojos del Salar y piletones de extracción.','Guía bilingüe (opcional, con reserva previa y costo adicional).','Gastos personales.'],
 reco:'Llevar calzado cómodo, abrigo, protector solar, anteojos de sol, gorra o sombrero, agua y efectivo para el almuerzo y posibles entradas.',
 nota:''
},
32:{
 intro:'Una jornada para descubrir la exuberante selva de montaña de Jujuy. Viajamos desde San Salvador de Jujuy hacia las Yungas, atravesando los paisajes productivos del ramal jujeño, para recorrer dos circuitos del Parque Nacional Calilegua y conocer algunos de sus rincones más especiales: la Fuente del Jaguar, el Refugio del Tapir y el Cañón de los Loros.',
 datos:[['Duración','Jornada completa'],['Guía','En español']],
 ruta:[['Camino a las Yungas','Atravesamos la zona productiva del ramal jujeño, entre extensos cañaverales y paisajes característicos de la región.'],
  ['Parque Nacional Calilegua · Primer circuito','Caminata interpretativa por senderos habilitados, acompañados por el guía de la excursión. Durante el recorrido descubrimos la flora y buscamos avistar aves y fauna autóctona.'],
  ['Fuente del Jaguar, Refugio del Tapir y Cañón de los Loros','Visitamos estos atractivos naturales en un recorrido por el corazón de las Yungas, acompañados por un guía local de San Francisco, que nos acerca a la riqueza natural de la región.'],
  ['San Francisco','Pausa en el pueblo para almorzar (almuerzo no incluido).'],
  ['Parque Nacional Calilegua · Segundo circuito','Después del almuerzo regresamos al parque para realizar una segunda caminata guiada por un sendero diferente, acompañados por el guía de la excursión.']],
 cierre:'Regreso a San Salvador de Jujuy al finalizar el recorrido.',
 si:['Traslado ida y vuelta en combi desde San Salvador de Jujuy.','Wi-Fi a bordo.','Guía acompañante durante todo el recorrido.','Guía local de San Francisco para el circuito Fuente del Jaguar, Refugio del Tapir y Cañón de los Loros.','Coordinación y asistencia durante la excursión.','Seguro de pasajeros.','<b class="kitx">Kit de Wamani</b> para cada pasajero.'],
 no:['Almuerzo y otras comidas.','Actividades opcionales.','Gastos personales.'],
 reco:'Llevar calzado cerrado y cómodo para caminar, ropa liviana de manga larga, repelente, protector solar, piloto o campera impermeable liviana y gorra o sombrero. También se recomienda llevar cámara o binoculares para el avistaje de aves.',
 nota:''
},
28:{
 intro:'Una jornada para descubrir algunos de los paisajes y pueblos más emblemáticos del norte argentino. Recorremos la Quebrada de Humahuaca, entre formaciones geológicas sorprendentes, iglesias coloniales y ferias de artesanos, con el broche de oro en el Mirador del Hornocal y su impresionante Serranía de los 14 Colores.',
 datos:[['Duración','Aproximadamente 10 horas'],['Guía','En español']],
 ruta:[['Tilcara','Primera parada para desayunar, utilizar los servicios y realizar una pausa antes de continuar el recorrido.'],
  ['Mesón de Yacoraite · La Pollera de la Coya','Parada fotográfica para contemplar esta particular formación geológica.'],
  ['Uquía','Visita a la iglesia, donde se encuentran las pinturas de los Ángeles Arcabuceros, y caminata por la Quebrada de la Señorita, entre sus característicos paredones rojizos.'],
  ['Humahuaca','Tiempo libre para almorzar, recorrer la plaza principal y visitar la feria de artesanos (almuerzo no incluido).'],
  ['Mirador del Hornocal','Ascendemos hasta los 4.350 msnm para contemplar la imponente Serranía de los 14 Colores. Contamos con aproximadamente una hora para disfrutar del paisaje y tomar fotografías.'],
  ['Trópico de Capricornio','Parada breve para fotografiar el hito y el reloj solar, con posibilidad de recorrer los puestos de recuerdos.']],
 cierre:'Regreso a San Salvador de Jujuy por la tarde.',
 si:['Traslado ida y vuelta en combi habilitada, con aire acondicionado y calefacción.','Wi-Fi a bordo.','Guía profesional en español durante todo el recorrido.','Coordinación y asistencia durante la excursión.','Seguro de pasajeros.','Paradas fotográficas en los principales miradores.','<b class="kitx">Kit de Wamani</b> para cada pasajero.'],
 no:['Almuerzo.','Entrada al Hornocal (se abona en efectivo a la comunidad local).','Guía bilingüe (opcional, con reserva previa y costo adicional).','Gastos personales.'],
 reco:'Llevar calzado cómodo, abrigo (en el Hornocal hace frío y viento durante todo el año), protector solar, anteojos de sol, gorra o sombrero, cámara o celular para fotografías, agua y efectivo para el almuerzo y la entrada al Hornocal.',
 nota:'El orden de las paradas puede variar según las condiciones del día.'
}};

var ENC_LUGAR = 'Parque San Martín, San Salvador de Jujuy';
var ENC_HORA  = '8:00 h';
var ENC_TXT   = 'Al subir a la combi te entregamos el <b class="kitx">Kit de Wamani</b>: una botellita de agua, caramelos, snacks y un llavero de recuerdo para acompañarte durante todo el recorrido.';

function pintarInfo(){
  var c = document.getElementById('f-info');
  if (!c) return;
  var i = est.dest ? INFO[est.dest.id] : null;
  if (!i){ c.innerHTML = ''; return; }
  var html = '<p class="intro">' + i.intro + '</p><dl class="datos">';
  for (var k=0;k<i.datos.length;k++)
    html += '<div><dt>' + i.datos[k][0] + '</dt><dd>' + i.datos[k][1] + '</dd></div>';
  html += '</dl>';
  html += '<div class="enc-box"><div class="enc-h"><span class="pin" aria-hidden="true"></span>'
        + '<span class="enc-t">Nos encontramos en</span>'
        + '<span class="enc-l">' + ENC_LUGAR + '</span>'
        + '<span class="enc-hr">' + ENC_HORA + '</span></div>'
        + '<p class="enc-p">' + ENC_TXT + '</p></div>';
  html += '<div class="cols"><div><h3>El recorrido</h3><ul class="ruta">';
  for (var r=0;r<i.ruta.length;r++)
    html += '<li><b>' + i.ruta[r][0] + '</b><span>' + i.ruta[r][1] + '</span></li>';
  html += '</ul><p class="cierre">' + i.cierre + '</p></div>';
  html += '<div class="bloques"><div class="bq si"><h4>Qué incluye</h4><ul>';
  for (var s=0;s<i.si.length;s++) html += '<li>' + i.si[s] + '</li>';
  html += '</ul></div><div class="bq no"><h4>No incluye</h4><ul>';
  for (var n=0;n<i.no.length;n++) html += '<li>' + i.no[n] + '</li>';
  html += '</ul></div><div class="bq"><h4>Recomendaciones</h4><p>' + i.reco + '</p></div></div></div>';
  if (i.nota) html += '<p class="nota">' + i.nota + '</p>';
  c.innerHTML = html;
}

/* A proposito el mismo nombre de evento que usa la portada ("clic_whatsapp"): ese ya esta
   marcado como evento clave en Analytics, asi que los WhatsApp de esta pagina entran en la
   misma cuenta y se pueden comparar con los del resto del sitio. El parametro "desde" dice
   que salieron de aca. */
function duda(){
  var t = 'Hola, necesito hablar con alguien de Wamani por La Combi';
  if (est.dest) t += ' a ' + est.dest.titulo;
  if (est.fecha) t += ' del ' + est.fecha.txt;
  medir('clic_whatsapp', {
    desde: 'combi',
    excursion: est.dest ? est.dest.titulo : 'general'
  });
  window.open(WA + encodeURIComponent(t + '.'), '_blank');
}

var cont = document.getElementById('lista-destinos');
DESTINOS.forEach(function(d){
  var chips = d.fechas.map(function(f){ return '<span class="chip">' + f.txt.replace(/^[a-zá-ú]+ /,'') + '</span>'; }).join('');
  var el = document.createElement('button');
  el.className = 'card';
  el.setAttribute('data-dest', d.id);
  el.innerHTML =
    '<img src="/web/img/combi-' + d.id + '.jpg" alt="" onerror="this.style.display=\'none\'"><div class="velo"></div>' +
    '<span class="tag">' + pesos(d.precio) + '<i>por persona</i></span>' +
    '<div class="cuerpo">' +
      '<span class="zona">' + d.titulo + '</span>' +
      '<span class="lugar">' + d.lugar + '</span>' +
      '<div class="chips">' + chips + '</div>' +
      '<span class="ver">Reservar →</span>' +
    '</div>';
  cont.appendChild(el);
});

function abrirDestino(id){
  est.dest = DESTINOS.filter(function(d){ return d.id == id; })[0];
  est.fecha = null;
  pintarFechas();
  medir('ver_destino_combi', { destino: est.dest.titulo });
  ir('p-fechas');
}

function pintarFechas(){
  document.getElementById('f-titulo').textContent = est.dest.titulo;
  document.getElementById('f-bajada').textContent = est.dest.lugar + ' · ' + est.dest.bajada;
  var l = document.getElementById('f-lista');
  l.innerHTML = '';
  est.dest.fechas.forEach(function(f, i){
    var row = document.createElement('div');
    row.className = 'fila';
    row.innerHTML = '<span class="fecha">' + f.txt + '</span>' +
      '<span class="cupo ' + (f.libres <= CORTE ? 'poco' : '') + '">' + cupoTexto(f.libres) + '</span>' +
      '<span class="precio" style="font-weight:700">' + pesos(est.dest.precio) + '</span>' +
      '<button class="btn chico" data-fecha="' + i + '">Elegir</button>';
    l.appendChild(row);
  });
  pintarInfo();
}

function abrirButacas(i){
  est.fecha = est.dest.fechas[i];
  est.butacas = 1;
  pintarButacas();
  medir('elegir_fecha_combi', { destino: est.dest.titulo, fecha: est.fecha.txt });
  ir('p-butacas');
}

function pintarButacas(){
  document.getElementById('b-titulo').textContent = est.dest.titulo;
  document.getElementById('b-bajada').textContent = est.dest.lugar + ' · ' + est.fecha.txt;
  document.getElementById('b-cupo').textContent = cupoTexto(est.fecha.libres);
  pintarTotal();
}
function pintarTotal(){
  document.getElementById('b-num').textContent = est.butacas;
  document.getElementById('b-cuenta').textContent = est.butacas + ' × ' + pesos(est.dest.precio);
  document.getElementById('b-total').textContent = pesos(est.butacas * est.dest.precio);
  document.getElementById('b-menos').disabled = est.butacas <= 1;
  document.getElementById('b-mas').disabled = est.butacas >= est.fecha.libres;
}

function abrirDatos(){
  document.getElementById('d-bajada').textContent =
    est.dest.titulo + ' · ' + est.fecha.txt + ' · ' + est.butacas + ' butaca' + (est.butacas===1?'':'s') +
    ' · ' + pesos(est.butacas * est.dest.precio);
  var c = document.getElementById('d-pasajeros');
  c.innerHTML = '';
  for (var i = 1; i <= est.butacas; i++){
    var g = document.createElement('div');
    g.className = 'grupo';
    g.innerHTML = '<p class="eti">Datos para el seguro · pasajero ' + i + '</p>' +
      '<div class="campos">' +
      '<div><label for="n' + i + '">Nombre y apellido</label><input type="text" id="n' + i + '"></div>' +
      '<div><label for="dn' + i + '">DNI</label><input type="text" id="dn' + i + '"></div>' +
      '<div><label for="fn' + i + '">Fecha de nacimiento</label><input type="text" id="fn' + i + '" placeholder="14/06/1994"></div>' +
      '</div>';
    c.appendChild(g);
  }
  document.getElementById('d-acepto').checked = false;
  document.getElementById('d-error').hidden = true;
  medir('empezar_datos_combi', {
    destino: est.dest.titulo, fecha: est.fecha.txt, butacas: est.butacas
  });
  ir('p-datos');
}

function validar(){
  var faltan = 0, campos = document.querySelectorAll('#p-datos input[type=text]');
  for (var i=0;i<campos.length;i++){
    var vacio = campos[i].value.trim() === '';
    campos[i].classList.toggle('mal', vacio);
    if (vacio) faltan++;
  }
  var err = document.getElementById('d-error');
  if (faltan){
    err.textContent = 'Faltan ' + faltan + ' dato' + (faltan===1?'':'s') + '. El seguro necesita todos.';
    err.hidden = false; return false;
  }
  if (!document.getElementById('d-acepto').checked){
    err.textContent = 'Para reservar hay que aceptar las condiciones.';
    err.hidden = false; return false;
  }
  err.hidden = true; return true;
}

var enviando = false;
async function confirmarReserva(){
  if (enviando || !validar()) return;
  enviando = true;
  var boton = document.getElementById('d-confirmar');
  boton.disabled = true; boton.textContent = 'Guardando tu lugar…';
  var pax = [];
  for (var i = 1; i <= est.butacas; i++){
    pax.push({
      nombre: document.getElementById('n' + i).value.trim(),
      dni: document.getElementById('dn' + i).value.trim(),
      nacimiento: document.getElementById('fn' + i).value.trim()
    });
  }
  try {
    var r = await fetch('/web/combi-reserva', {
      method:'POST', headers:{'Content-Type':'application/json'},
      body: JSON.stringify({
        salidaId: est.fecha.id, butacas: est.butacas,
        whatsapp: document.getElementById('c-wa').value.trim(),
        email: document.getElementById('c-mail').value.trim(),
        pasajeros: pax
      })
    });
    var j = await r.json();
    if (!j.ok){
      var err = document.getElementById('d-error');
      err.textContent = j.error || 'No se pudo guardar la reserva. Escribinos por WhatsApp.';
      err.hidden = false;
      boton.disabled = false; boton.textContent = 'Confirmar reserva'; enviando = false;
      return;
    }
    mostrarListo(j);
  } catch (e) {
    var err2 = document.getElementById('d-error');
    err2.textContent = 'No se pudo guardar la reserva. Escribinos por WhatsApp.';
    err2.hidden = false;
    boton.disabled = false; boton.textContent = 'Confirmar reserva'; enviando = false;
  }
}

function mostrarListo(j){
  var total = j.total;
  medir('reserva_combi', {
    destino: est.dest.titulo, fecha: est.fecha.txt, butacas: est.butacas,
    value: total, currency: 'ARS', transaction_id: j.referencia
  });
  /* Y ADEMAS el evento estandar de Google, "purchase".
     Analytics solo deja marcar como evento clave los eventos que ya vio alguna vez, asi
     que "reserva_combi" no se puede marcar hasta que entre la primera reserva. "purchase"
     en cambio ya viene marcado de fabrica y no se puede desmarcar, y es el que entienden
     Google Ads y los informes de ingresos. Mandamos los dos: "reserva_combi" para leer el
     embudo en castellano, y "purchase" para que la venta cuente como conversion y con su
     plata desde la primera. */
  medir('purchase', {
    transaction_id: j.referencia,
    value: total,
    currency: 'ARS',
    items: [{
      item_id: 'combi-' + est.dest.id,
      item_name: est.dest.titulo,
      item_category: 'La Combi',
      price: est.dest.precio,
      quantity: est.butacas
    }]
  });
  document.getElementById('l-resumen').textContent =
    'Reserva ' + j.referencia + ' · ' + est.dest.titulo + ' · ' + est.fecha.txt +
    ' · ' + est.butacas + ' butaca' + (est.butacas===1?'':'s');
  document.getElementById('l-monto').textContent = 'Transferí ' + pesos(total);
  document.getElementById('l-reloj').innerHTML =
    '<b>Tenés ' + HORAS + ' horas</b> para transferir. Después el lugar vuelve a quedar disponible.';
  var filas = '<dt>Alias</dt><dd>' + ALIAS + '</dd>';
  if (CVU) filas += '<dt>CVU</dt><dd>' + CVU + '</dd>';
  if (TITULAR) filas += '<dt>Titular</dt><dd>' + TITULAR + '</dd>';
  filas += '<dt>Referencia</dt><dd>' + j.referencia + '</dd>';
  document.getElementById('l-datos').innerHTML = filas;
  ir('p-listo');
}

document.addEventListener('click', function(e){
  var t = e.target.closest ? (e.target.closest('[data-dest],[data-fecha],[data-ir]') || e.target) : e.target;
  if (t.dataset && t.dataset.dest) abrirDestino(t.dataset.dest);
  else if (t.dataset && t.dataset.fecha) abrirButacas(parseInt(t.dataset.fecha,10));
  else if (t.dataset && t.dataset.ir) ir(t.dataset.ir);
});
document.getElementById('b-menos').onclick = function(){ if (est.butacas>1){ est.butacas--; pintarTotal(); } };
document.getElementById('b-mas').onclick = function(){ if (est.butacas<est.fecha.libres){ est.butacas++; pintarTotal(); } };
/* Las flechas de la página hacen lo mismo que el botón atrás del navegador, así el
   historial no se llena de idas y vueltas. */
document.getElementById('f-volver').onclick = function(){ history.back(); };
document.getElementById('b-volver').onclick = function(){ history.back(); };
document.getElementById('b-seguir').onclick = abrirDatos;
document.getElementById('d-volver').onclick = function(){ history.back(); };
document.getElementById('d-confirmar').onclick = confirmarReserva;
/* El atajo de las agencias: el mensaje arranca siempre con "Soy una agencia de viajes",
   igual que en la portada, para poder filtrarlas en el CRM buscando esa frase. */
document.getElementById('btn-agencia').onclick = function(){
  medir('clic_whatsapp', { desde: 'agencia', excursion: 'agencia' });
  window.open(WA + encodeURIComponent('¡Hola! Soy una agencia de viajes, estaba viendo La Combi de Wamani y quisiera contactarme con ustedes para trabajar en conjunto.'), '_blank');
};
document.getElementById('wa-flota').onclick = duda;
document.getElementById('tira-wa').onclick = duda;
document.getElementById('ver-cond').onclick = function(e){
  e.preventDefault();
  medir('ver_condiciones_combi', { destino: est.dest ? est.dest.titulo : '' });
  document.getElementById('cond').showModal();
};
document.getElementById('cond-cerrar').onclick = function(){ document.getElementById('cond').close(); };
</script>
</body>
</html>
""");

        return sb.ToString();
    }

    // Texto a literal de JavaScript, con las comillas puestas.
    private static string Json(string? s) =>
        System.Text.Json.JsonSerializer.Serialize(s ?? "");

    // La página cuando todavía no hay ninguna fecha cargada en la grilla. No se deja la
    // página vacía: el que llegó de la publicidad tiene que poder escribir igual.
    public static string SinFechas(string whatsapp) => """
<!DOCTYPE html><html lang="es"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>La Combi de Wamani</title>
<meta name="robots" content="noindex">
<link rel="icon" href="/logo/wamani-icono-192.png">
<style>body{margin:0;background:#efe5d6;color:#2a211a;font-family:system-ui,sans-serif;
display:flex;min-height:100vh;align-items:center;justify-content:center;padding:24px;text-align:center}
a{color:#c44a2f}</style></head><body><div>
<h1>La Combi de Wamani</h1>
<p>Por ahora no hay fechas abiertas. Escribinos y te avisamos apenas salgan.</p>
<p><a href="https://wa.me/WPP">Escribinos por WhatsApp</a> · <a href="/">Volver al inicio</a></p>
</div></body></html>
""".Replace("WPP", whatsapp);
}
