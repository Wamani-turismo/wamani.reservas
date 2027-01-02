using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

// Usar formato de números "neutro" (con punto) internamente, para que los campos
// numéricos de los formularios funcionen igual sin importar el idioma de la compu.
// Los montos en pantalla igual se muestran en formato argentino ($ 35.000) porque
// se formatean con la cultura es-AR explícita donde corresponde.
var culturaNeutra = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culturaNeutra;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culturaNeutra;

// Licencia gratuita de QuestPDF (uso permitido para empresas chicas)
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// En internet (Render) el servidor nos dice en qué "puerto" tenemos que escuchar
// con la variable PORT. En tu compu esta variable no existe y se usa la config de siempre.
var puertoInternet = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(puertoInternet))
    builder.WebHost.UseUrls($"http://0.0.0.0:{puertoInternet}");

// Permitir subir varios comprobantes (fotos) en un mismo guardado sin que se corte.
// Por defecto el servidor limita el envío a ~30 MB; lo subimos a 100 MB porque las
// fotos de celular pesan bastante y con 3 o más se pasaba de ese límite.
const long limiteSubida = 100L * 1024 * 1024; // 100 MB
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = limiteSubida);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = limiteSubida;
    o.ValueCountLimit = int.MaxValue;
});

// Páginas web (Razor Pages) — TODAS requieren login, menos la página de entrar
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
});

// Login por cookie (un usuario por socio)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/Login";
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();

// COMPRIMIR TODO LO QUE SE MANDA AL VISITANTE.
// Hasta ahora el sitio no comprimia nada: el diccionario de traducciones viajaba
// entero (194 KB) en cada visita y la portada otros 110 KB. Con esto viajan en una
// fraccion de eso. Se suman a mano los tipos que ASP.NET no comprime por defecto:
// las tipografias de la marca y los SVG.
builder.Services.AddResponseCompression(opciones =>
{
    opciones.EnableForHttps = true;
    opciones.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
        .Concat(new[] { "application/x-font-ttf", "font/ttf", "font/woff", "image/svg+xml", "application/manifest+json" });
});
builder.Services.AddScoped<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();

// ---- Que la sesión NO se cierre en cada actualización ----
//
// La cookie de "estás logueado" va firmada con una llave. Por defecto esa llave vive en la
// memoria del servidor, así que cada vez que se sube un cambio la app se reinicia, la llave
// se pierde y todas las cookies dejan de valer: hay que volver a entrar con usuario y clave.
//
// Guardándola en el disco de Render (el mismo que ya se usa para los comprobantes), la
// llave sobrevive al reinicio y la sesión sigue abierta.
//
// El nombre de la aplicación tiene que quedar FIJO: es parte de la firma, y si cambia, las
// cookies viejas también dejan de valer.
// Antes esto se hacía SÓLO si existía la variable UPLOADS_DIR: si por lo que fuera no
// estaba, no se avisaba en ningún lado y la sesión volvía a cerrarse en cada actualización
// sin que se entendiera por qué. Ahora siempre se guardan en algún lado, y en el arranque
// queda escrito en los registros de Render en qué carpeta, para poder mirarlo.
var carpetaLlaves = Environment.GetEnvironmentVariable("UPLOADS_DIR");
if (string.IsNullOrWhiteSpace(carpetaLlaves) && Directory.Exists("/var/data"))
{
    // El disco persistente de Render, por si la variable se borró de la configuración
    carpetaLlaves = "/var/data";
}
if (string.IsNullOrWhiteSpace(carpetaLlaves))
{
    // Último recurso (la compu de casa): al lado del proyecto
    carpetaLlaves = builder.Environment.ContentRootPath;
}

var dirLlaves = Path.Combine(carpetaLlaves, "llaves-sesion");
try
{
    Directory.CreateDirectory(dirLlaves);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(dirLlaves))
        .SetApplicationName("wamani-reservas");
    Console.WriteLine($"[sesion] Las llaves se guardan en: {dirLlaves}");
}
catch (Exception ex)
{
    // Si la carpeta no se puede crear, la app tiene que arrancar igual: lo único que pasa
    // es que hay que volver a entrar con usuario y clave después de cada actualización.
    Console.WriteLine($"[sesion] NO se pudieron guardar las llaves en {dirLlaves}: {ex.Message}");
    Console.WriteLine("[sesion] La sesion se va a cerrar en cada actualizacion hasta que se resuelva.");
}

// Base de datos:
//  - En internet (Render): PostgreSQL (los datos NO se borran al actualizar).
//    Render nos da la conexión en la variable de entorno DATABASE_URL.
//  - En tu compu: SQLite (el archivo "wamani.db" al lado del proyecto), como hasta ahora.
var conexionPostgres = Environment.GetEnvironmentVariable("DATABASE_URL");
builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (!string.IsNullOrWhiteSpace(conexionPostgres))
        options.UseNpgsql(ConvertirUrlPostgres(conexionPostgres));
    else
        options.UseSqlite(builder.Configuration.GetConnectionString("Default")
            ?? "Data Source=wamani.db");
});

var app = builder.Build();

// Crea el archivo de base de datos y las tablas si no existen todavía
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    // --- Arreglos de tablas/columnas que SOLO valen para SQLite (tu compu) ---
    // En Postgres (internet) NO hace falta nada de esto: EnsureCreated() ya crea
    // todas las tablas con todas las columnas a partir del modelo. Este SQL usa
    // sintaxis propia de SQLite (PRAGMA, AUTOINCREMENT, tipos TEXT/INTEGER) y
    // rompería en Postgres, por eso se ejecuta únicamente cuando la base es SQLite.
    if (db.Database.IsSqlite())
    {
    // Agrega columnas nuevas SIN borrar los datos existentes (para bases ya creadas)
    EnsureSqliteColumn(db, "Usuarios", "SoloTravesias", "INTEGER NOT NULL DEFAULT 0");
    // Travesias: cuantos guias van, y cuantos liberaron en cada fila (diciembre 2026)
    EnsureSqliteColumn(db, "TravTravesias", "Guias", "INTEGER NOT NULL DEFAULT 2");
    EnsureSqliteColumn(db, "TravFechas", "Guias", "INTEGER NOT NULL DEFAULT 2");
    EnsureSqliteColumn(db, "TravCostos", "Liberados", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "TravReservas", "Email", "TEXT NULL");
    EnsureSqliteColumn(db, "TravGastos", "Comprobante", "TEXT NULL");
    EnsureSqliteColumn(db, "TravPagos", "Comprobante", "TEXT NULL");
    EnsureSqliteColumn(db, "TravFechas", "GuiasManual", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "TravTravesias", "Lugares", "TEXT NULL");
    // El sello de quien toco cada fila (ver Models/Travesias.cs).
    // TravPagos entro a la lista el 30/12/2026: era la unica tabla del modulo sin
    // firma, y justo es la de la plata que entra.
    foreach (var t in new[] { "TravCostos", "TravGastos", "TravReservas", "TravExtras", "TravPagos" })
    {
        EnsureSqliteColumn(db, t, "QuienToco", "TEXT NULL");
        EnsureSqliteColumn(db, t, "TocadoEl",  "TEXT NULL");
    }
    EnsureSqliteColumn(db, "TravGastos", "CostoId", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "TravGastos", "Liberados", "INTEGER NOT NULL DEFAULT 0");
    // La nota escrita en la salida, que no la pisa el molde (ver Models/Travesias.cs).
    // Arranca apagada a proposito: hoy todas las notas de los operativos son copias
    // de la plantilla, asi que la primera vez que se guarden los costos se van a
    // poner al dia solas.
    EnsureSqliteColumn(db, "TravGastos", "NotaPropia", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Reservas", "PrecioManual", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Reservas", "EsTravesia", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Reservas", "DescuentoMonto", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "Reservas", "DescuentoMotivo", "TEXT NULL");
    EnsureSqliteColumn(db, "Reservas", "CantidadMenores", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Excursiones", "EsTravesia", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "OperativoGastos", "Comprobante", "TEXT NULL");
    EnsureSqliteColumn(db, "Excursiones", "GuiaBreve", "TEXT NULL");
    EnsureSqliteColumn(db, "Excursiones", "Recomendaciones", "TEXT NULL");
    EnsureSqliteColumn(db, "Excursiones", "LugaresVisitar", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "Sena", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "OperativoProveedores", "Saldo", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "OperativoProveedores", "ComprobanteSena", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "ComprobanteSaldo", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "ParaQuien", "TEXT NULL");
    EnsureSqliteColumn(db, "Proveedores", "Precio", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "Excursiones", "MaximoPersonas", "INTEGER NOT NULL DEFAULT 8");
    EnsureSqliteColumn(db, "Excursiones", "CantidadGuias", "INTEGER NOT NULL DEFAULT 1");
    EnsureSqliteColumn(db, "GastosExcursion", "TipoCalculo", "TEXT NOT NULL DEFAULT 'Por persona'");
    EnsureSqliteColumn(db, "GastosExcursion", "EsProveedor", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "OperativoGastos", "FechaPago", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoGastos", "PrecioUnitario", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoGastos", "TipoCalculo", "TEXT NOT NULL DEFAULT 'Por persona'");
    EnsureSqliteColumn(db, "OperativoGastos", "ReservaId", "INTEGER NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "FechaSena", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "FechaSaldo", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "ReservaId", "INTEGER NULL");
    EnsureSqliteColumn(db, "Excursiones", "EsAMedida", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Excursiones", "EsPersonalizada", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Excursiones", "EsCombi", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "Excursiones", "EsSelecta", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "GastosEmpresa", "DelFondo", "INTEGER NOT NULL DEFAULT 0");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""IngresosExtra"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_IngresosExtra"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""Motivo"" TEXT NOT NULL DEFAULT 'Comisión',
            ""Descripcion"" TEXT NOT NULL DEFAULT '',
            ""DeQuien"" TEXT NULL,
            ""Monto"" TEXT NOT NULL DEFAULT '0',
            ""Comprobante"" TEXT NULL
        );");
    // Fondo de inversión: la plata que se aparta para crecer, guardada en dólares
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""MovimientosFondo"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MovimientosFondo"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""Tipo"" TEXT NOT NULL DEFAULT 'Aporte',
            ""Concepto"" TEXT NOT NULL DEFAULT '',
            ""Quien"" TEXT NULL,
            ""Dolares"" TEXT NOT NULL DEFAULT '0',
            ""Pesos"" TEXT NOT NULL DEFAULT '0',
            ""TipoCambio"" TEXT NOT NULL DEFAULT '0',
            ""Comprobante"" TEXT NULL,
            ""Nota"" TEXT NULL
        );");
    // Control de caja: la plata contada de verdad contra lo que dice el sistema
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""ArqueosCaja"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ArqueosCaja"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""SaldoReal"" TEXT NOT NULL DEFAULT '0',
            ""SaldoSistema"" TEXT NOT NULL DEFAULT '0',
            ""Motivo"" TEXT NOT NULL DEFAULT 'No sabemos de dónde viene',
            ""Nota"" TEXT NULL,
            ""Comprobante"" TEXT NULL,
            ""Ajustado"" INTEGER NOT NULL DEFAULT 0,
            ""AjusteIngresoId"" INTEGER NULL,
            ""AjusteGastoId"" INTEGER NULL
        );");
    // Travesías: en qué lugar de la ruta es el hospedaje, y el grupo que duerme ahí
    EnsureSqliteColumn(db, "OperativoProveedores", "Lugar", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "Personas", "INTEGER NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "PrecioPorPersona", "TEXT NULL");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""EtapasExcursion"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EtapasExcursion"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Orden"" INTEGER NOT NULL DEFAULT 1,
            ""Lugar"" TEXT NOT NULL DEFAULT '',
            ""ProveedorId"" INTEGER NULL,
            ""PrecioPorPersona"" TEXT NOT NULL DEFAULT '0',
            ""Incluye"" TEXT NULL
        );");

    // Crea las tablas nuevas si no existen (EnsureCreated no las agrega a una base ya creada)
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""GastosExcursion"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_GastosExcursion"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Nombre"" TEXT NOT NULL,
            ""Precio"" TEXT NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""OperativoGastos"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_OperativoGastos"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Fecha"" TEXT NOT NULL,
            ""Nombre"" TEXT NOT NULL,
            ""Precio"" TEXT NOT NULL,
            ""Comprado"" INTEGER NOT NULL,
            ""Comprobante"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""OperativoSalidas"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_OperativoSalidas"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Fecha"" TEXT NOT NULL,
            ""ServiciosPagados"" INTEGER NOT NULL,
            ""Comprobante"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Usuarios"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Usuarios"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL,
            ""NombreUsuario"" TEXT NOT NULL,
            ""PasswordHash"" TEXT NOT NULL,
            ""Activo"" INTEGER NOT NULL
        );");
    // Acceso limitado de un colaborador a UNA sola excursión
    EnsureSqliteColumn(db, "Usuarios", "ExcursionesPermitidas", "TEXT NULL");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Interesados"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Interesados"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL,
            ""Telefono"" TEXT NULL,
            ""ExcursionId"" INTEGER NULL,
            ""Excursion"" TEXT NOT NULL,
            ""FechaDesde"" TEXT NOT NULL,
            ""FechaHasta"" TEXT NOT NULL,
            ""CreadoEl"" TEXT NOT NULL
        );");
    // La región que quiere conocer (Quebrada / Yungas / Puna / Valles). Es lo que se
    // cruza para unir a los que viajan solos; la excursión pasó a ser opcional.
    EnsureSqliteColumn(db, "Interesados", "Region", "TEXT NOT NULL DEFAULT ''");
    // La región de cada excursión, para cruzarla con lo que pide el interesado
    EnsureSqliteColumn(db, "Excursiones", "Region", "TEXT NOT NULL DEFAULT ''");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""GastosEmpresa"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_GastosEmpresa"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""Tipo"" TEXT NOT NULL,
            ""Descripcion"" TEXT NOT NULL,
            ""Monto"" TEXT NOT NULL,
            ""Comprobante"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Retiros"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Retiros"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""Quien"" TEXT NULL,
            ""Descripcion"" TEXT NULL,
            ""Monto"" TEXT NOT NULL,
            ""Comprobante"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Aportes"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Aportes"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL,
            ""Quien"" TEXT NULL,
            ""Descripcion"" TEXT NULL,
            ""Monto"" TEXT NOT NULL,
            ""Comprobante"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Pasajeros"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Pasajeros"" PRIMARY KEY AUTOINCREMENT,
            ""ReservaId"" INTEGER NOT NULL,
            ""NombreCompleto"" TEXT NOT NULL,
            ""Dni"" TEXT NULL,
            ""FechaNacimiento"" TEXT NULL,
            ""Telefono"" TEXT NULL,
            ""Email"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Proveedores"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Proveedores"" PRIMARY KEY AUTOINCREMENT,
            ""Tipo"" TEXT NOT NULL,
            ""Nombre"" TEXT NOT NULL,
            ""Contacto"" TEXT NULL,
            ""Activo"" INTEGER NOT NULL,
            ""Precio"" TEXT NOT NULL DEFAULT '0'
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""OperativoProveedores"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_OperativoProveedores"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Fecha"" TEXT NOT NULL,
            ""Tipo"" TEXT NOT NULL,
            ""ProveedorId"" INTEGER NULL,
            ""ProveedorNombre"" TEXT NOT NULL,
            ""Total"" TEXT NOT NULL,
            ""Sena"" TEXT NOT NULL DEFAULT '0',
            ""Saldo"" TEXT NOT NULL DEFAULT '0',
            ""ComprobanteSena"" TEXT NULL,
            ""ComprobanteSaldo"" TEXT NULL,
            ""ParaQuien"" TEXT NULL
        );");
    // --- Tablas de la LANDING (contenido de la web pública) ---
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""ContenidoWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ContenidoWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Whatsapp"" TEXT NOT NULL, ""Instagram"" TEXT NOT NULL, ""Facebook"" TEXT NOT NULL,
            ""Linktree"" TEXT NOT NULL, ""Email"" TEXT NOT NULL, ""Ubicacion"" TEXT NOT NULL,
            ""HeroTexto"" TEXT NOT NULL, ""Quienes1"" TEXT NOT NULL, ""Quienes2"" TEXT NOT NULL, ""Quienes3"" TEXT NOT NULL
        );");
    // Las opiniones de Google que se muestran en /receptivo (antes estaban escritas a mano)
    EnsureSqliteColumn(db, "ContenidoWeb", "GooglePuntaje", "TEXT NOT NULL DEFAULT '5,0'");
    EnsureSqliteColumn(db, "ContenidoWeb", "GoogleOpiniones", "INTEGER NOT NULL DEFAULT 19");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""ExcursionesWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ExcursionesWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Clave"" TEXT NOT NULL, ""Nombre"" TEXT NOT NULL, ""Chip"" TEXT NOT NULL,
            ""EsTravesia"" INTEGER NOT NULL, ""Color"" TEXT NOT NULL, ""Foto"" TEXT NOT NULL,
            ""Resumen"" TEXT NOT NULL, ""Datos"" TEXT NOT NULL, ""Itinerario"" TEXT NOT NULL,
            ""Incluye"" TEXT NOT NULL, ""Llevar"" TEXT NOT NULL, ""Orden"" INTEGER NOT NULL, ""Activa"" INTEGER NOT NULL
        );");
    EnsureSqliteColumn(db, "ExcursionesWeb", "Fotos", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "EsSelecta", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "ExcursionesWeb", "TituloSeo", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "ItinerarioLargo", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "FotoFicha", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "TituloSeoEn", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "TituloSeoFr", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "TituloSeoPt", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "ResumenEn", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "ResumenFr", "TEXT NOT NULL DEFAULT ''");
    EnsureSqliteColumn(db, "ExcursionesWeb", "ResumenPt", "TEXT NOT NULL DEFAULT ''");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TestimoniosWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TestimoniosWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Texto"" TEXT NOT NULL, ""Nombre"" TEXT NOT NULL, ""Lugar"" TEXT NOT NULL,
            ""Orden"" INTEGER NOT NULL, ""Activo"" INTEGER NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""IntegrantesWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_IntegrantesWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL, ""Rol"" TEXT NOT NULL, ""Bio"" TEXT NOT NULL,
            ""Foto"" TEXT NOT NULL, ""Orden"" INTEGER NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""VideosWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_VideosWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Titulo"" TEXT NOT NULL, ""Descripcion"" TEXT NOT NULL, ""Archivo"" TEXT NOT NULL,
            ""Poster"" TEXT NOT NULL, ""Vertical"" INTEGER NOT NULL, ""Orden"" INTEGER NOT NULL, ""Activo"" INTEGER NOT NULL
        );");
    // Estas van al FINAL, cuando ya se crearon todas las tablas de arriba: si la columna
    // se pide sobre una tabla que todavía no existe, el ALTER TABLE falla.
    //
    // Noches: cuántas noches seguidas se duerme en un mismo lugar (2 noches en el mismo
    // hospedaje = una sola fila en el operativo, con el total calculado solo).
    // Cantidad: arrieros, caballos, guías y traslados, que se suben y bajan a mano en
    // cada salida porque no salen de ninguna fórmula.
    EnsureSqliteColumn(db, "EtapasExcursion", "Noches", "INTEGER NOT NULL DEFAULT 1");
    EnsureSqliteColumn(db, "EtapasExcursion", "Tipo", "TEXT NOT NULL DEFAULT 'Hospedaje'");
    EnsureSqliteColumn(db, "EtapasExcursion", "Cantidad", "INTEGER NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "Noches", "INTEGER NULL");
    EnsureSqliteColumn(db, "GastosExcursion", "Cantidad", "INTEGER NULL");
    EnsureSqliteColumn(db, "OperativoGastos", "Cantidad", "INTEGER NULL");
    // Nota escrita a mano al lado de cada costo de la excursión (el botón 📋)
    EnsureSqliteColumn(db, "GastosExcursion", "Comentario", "TEXT NULL");
    // La misma nota, pero de UNA salida puntual: en el operativo, por gasto y por proveedor
    EnsureSqliteColumn(db, "OperativoGastos", "Comentario", "TEXT NULL");
    // Gastos que se pagan en dos partes: seña y saldo, cada una con su día
    EnsureSqliteColumn(db, "OperativoGastos", "ConSena", "INTEGER NOT NULL DEFAULT 0");
    EnsureSqliteColumn(db, "OperativoGastos", "Sena", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "OperativoGastos", "Saldo", "TEXT NOT NULL DEFAULT '0'");
    EnsureSqliteColumn(db, "OperativoGastos", "FechaSena", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoGastos", "FechaSaldo", "TEXT NULL");
    EnsureSqliteColumn(db, "OperativoProveedores", "Comentario", "TEXT NULL");
    // Y la misma nota en los gastos de la empresa y en los ingresos extra, para desglosar
    // un movimiento que se cargó generalizado
    EnsureSqliteColumn(db, "GastosEmpresa", "Comentario", "TEXT NULL");
    EnsureSqliteColumn(db, "IngresosExtra", "Comentario", "TEXT NULL");
    // De qué SALIDA es un ingreso extra (los que se cargan desde el operativo).
    // Los de Extras, que no son de ninguna salida, quedan en null.
    EnsureSqliteColumn(db, "IngresosExtra", "ExcursionId", "INTEGER NULL");
    EnsureSqliteColumn(db, "IngresosExtra", "FechaSalida", "TEXT NULL");
    // Los ítems de la plantilla que se borraron a mano en una salida (para no recopiarlos)
    EnsureSqliteColumn(db, "OperativoSalidas", "ItemsBorrados", "TEXT NULL");

    // Las consultas que deja la gente con el formulario de la web
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""ConsultasWeb"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ConsultasWeb"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL, ""Email"" TEXT NULL, ""Telefono"" TEXT NULL,
            ""Tipo"" TEXT NOT NULL, ""Mensaje"" TEXT NOT NULL, ""Origen"" TEXT NULL,
            ""CreadaEl"" TEXT NOT NULL, ""Atendida"" INTEGER NOT NULL DEFAULT 0
        );");
    // El archivo que se puede adjuntar a una consulta (va en las dos bases, ver abajo)
    EnsureSqliteColumn(db, "ConsultasWeb", "ArchivoNombre", "TEXT NULL");
    EnsureSqliteColumn(db, "ConsultasWeb", "ArchivoGuardado", "TEXT NULL");
    // Quién movió plata: se anota una línea por cada guardado que cambia dinero
    // Libreta de alias de los proveedores (a quien transferir), agrupada por region
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""AliasProveedores"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_AliasProveedores"" PRIMARY KEY AUTOINCREMENT,
            ""Region"" TEXT NOT NULL DEFAULT 'Quebrada', ""Nombre"" TEXT NOT NULL DEFAULT '',
            ""Tipo"" TEXT NULL, ""Alias"" TEXT NULL, ""Entidad"" TEXT NULL, ""Titular"" TEXT NULL,
            ""Telefono"" TEXT NULL, ""Lugar"" TEXT NULL, ""Nota"" TEXT NULL
        );");
    EnsureSqliteColumn(db, "AliasProveedores", "Entidad", "TEXT NULL");
    // Las fechas ya programadas de La Combi de Wamani
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""SalidasCombi"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SalidasCombi"" PRIMARY KEY AUTOINCREMENT,
            ""ExcursionId"" INTEGER NOT NULL,
            ""Fecha"" TEXT NOT NULL,
            ""Butacas"" INTEGER NOT NULL DEFAULT 19,
            ""Estado"" TEXT NOT NULL DEFAULT 'Abierta',
            ""Nota"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Actividades"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Actividades"" PRIMARY KEY AUTOINCREMENT,
            ""Fecha"" TEXT NOT NULL, ""Usuario"" TEXT NOT NULL, ""Nombre"" TEXT NOT NULL,
            ""Que"" TEXT NOT NULL, ""Detalle"" TEXT NOT NULL, ""ExcursionId"" INTEGER NULL,
            ""Monto"" TEXT NOT NULL DEFAULT '0', ""EsIngreso"" INTEGER NOT NULL DEFAULT 0
        );");

    // ---------- OBJETIVOS: el tablero de trabajo de los socios ----------
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Sprints"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Sprints"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL DEFAULT '',
            ""Desde"" TEXT NOT NULL, ""Hasta"" TEXT NOT NULL,
            ""Comprometidas"" INTEGER NOT NULL DEFAULT 0,
            ""Cerrado"" INTEGER NOT NULL DEFAULT 0, ""CerradoEl"" TEXT NULL,
            ""Balance"" TEXT NULL, ""CreadoEl"" TEXT NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""Tareas"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Tareas"" PRIMARY KEY AUTOINCREMENT,
            ""Titulo"" TEXT NOT NULL DEFAULT '', ""Detalle"" TEXT NULL,
            ""Area"" TEXT NOT NULL DEFAULT '', ""Responsable"" TEXT NOT NULL DEFAULT '',
            ""Apoyo"" TEXT NULL, ""Estado"" TEXT NOT NULL DEFAULT 'Buzón',
            ""SprintId"" INTEGER NULL, ""Mes"" TEXT NULL, ""Limite"" TEXT NULL,
            ""EsperandoA"" TEXT NULL, ""Arrastres"" INTEGER NOT NULL DEFAULT 0,
            ""Orden"" INTEGER NOT NULL DEFAULT 0, ""CreadaEl"" TEXT NOT NULL,
            ""CreadaPor"" TEXT NULL, ""TerminadaEl"" TEXT NULL, ""TerminadaPor"" TEXT NULL,
            ""AceptadaPor"" TEXT NULL, ""AceptadaEl"" TEXT NULL,
            ""Archivada"" INTEGER NOT NULL DEFAULT 0
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TareaMovimientos"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TareaMovimientos"" PRIMARY KEY AUTOINCREMENT,
            ""TareaId"" INTEGER NOT NULL, ""Fecha"" TEXT NOT NULL,
            ""Quien"" TEXT NOT NULL DEFAULT '', ""De"" TEXT NOT NULL DEFAULT '',
            ""A"" TEXT NOT NULL DEFAULT '', ""Nota"" TEXT NULL
        );");
    // La nota a mano de cada tarjeta (por qué está frenada, qué hay que
    // definir), con su firma. Reemplaza a la vieja "EsperandoA".
    EnsureSqliteColumn(db, "Tareas", "Nota", "TEXT NULL");
    EnsureSqliteColumn(db, "Tareas", "NotaPor", "TEXT NULL");
    EnsureSqliteColumn(db, "Tareas", "NotaEl", "TEXT NULL");
    db.Database.ExecuteSqlRaw(@"
        UPDATE ""Tareas"" SET ""Nota"" = ""EsperandoA""
        WHERE ""Nota"" IS NULL AND ""EsperandoA"" IS NOT NULL;");

    // ---------- TRAVESIAS CON CANUTO TREKKING ----------
    // Tablas propias, aparte de todo el resto: esa plata es mitad de Canuto y no
    // puede entrar en la caja, los gastos ni los ingresos extra de Wamani.
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravTravesias"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravTravesias"" PRIMARY KEY AUTOINCREMENT,
            ""Nombre"" TEXT NOT NULL DEFAULT '', ""Detalle"" TEXT NULL,
            ""Dias"" INTEGER NOT NULL DEFAULT 5, ""Precio"" TEXT NOT NULL DEFAULT '0',
            ""Cupos"" INTEGER NOT NULL DEFAULT 20, ""Minimo"" INTEGER NOT NULL DEFAULT 4,
            ""Guias"" INTEGER NOT NULL DEFAULT 2,
            ""Orden"" INTEGER NOT NULL DEFAULT 0, ""Activa"" INTEGER NOT NULL DEFAULT 1
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravCostos"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravCostos"" PRIMARY KEY AUTOINCREMENT,
            ""TravesiaId"" INTEGER NOT NULL, ""Nombre"" TEXT NOT NULL DEFAULT '',
            ""Grupo"" TEXT NOT NULL DEFAULT 'Gastos', ""Base"" TEXT NOT NULL DEFAULT 'Por pasajero',
            ""Precio"" TEXT NOT NULL DEFAULT '0', ""Cuantos"" INTEGER NOT NULL DEFAULT 1,
            ""Dias"" INTEGER NOT NULL DEFAULT 1, ""Liberable"" INTEGER NOT NULL DEFAULT 0,
            ""EsGuia"" INTEGER NOT NULL DEFAULT 0, ""Nota"" TEXT NULL,
            ""AConfirmar"" TEXT NULL, ""Orden"" INTEGER NOT NULL DEFAULT 0
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravFechas"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravFechas"" PRIMARY KEY AUTOINCREMENT,
            ""TravesiaId"" INTEGER NOT NULL, ""Fecha"" TEXT NOT NULL,
            ""Cupos"" INTEGER NOT NULL DEFAULT 20, ""Estado"" TEXT NOT NULL DEFAULT 'Abierta',
            ""CerradaEl"" TEXT NULL, ""RendIngresos"" TEXT NOT NULL DEFAULT '0',
            ""RendGastos"" TEXT NOT NULL DEFAULT '0', ""RendCadaUno"" TEXT NOT NULL DEFAULT '0',
            ""RendAjuste"" TEXT NOT NULL DEFAULT '0', ""Nota"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravReservas"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravReservas"" PRIMARY KEY AUTOINCREMENT,
            ""FechaId"" INTEGER NOT NULL, ""Titular"" TEXT NOT NULL DEFAULT '',
            ""Pax"" INTEGER NOT NULL DEFAULT 1, ""PrecioPorPersona"" TEXT NOT NULL DEFAULT '0',
            ""Quien"" TEXT NOT NULL DEFAULT 'Wamani', ""Telefono"" TEXT NULL,
            ""Nota"" TEXT NULL, ""Creada"" TEXT NOT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravPasajeros"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravPasajeros"" PRIMARY KEY AUTOINCREMENT,
            ""ReservaId"" INTEGER NOT NULL, ""NombreCompleto"" TEXT NOT NULL DEFAULT '',
            ""Dni"" TEXT NULL, ""FechaNacimiento"" TEXT NULL, ""Telefono"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravPagos"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravPagos"" PRIMARY KEY AUTOINCREMENT,
            ""ReservaId"" INTEGER NOT NULL, ""Tipo"" TEXT NOT NULL DEFAULT 'Sena',
            ""Monto"" TEXT NOT NULL DEFAULT '0', ""Fecha"" TEXT NOT NULL,
            ""Quien"" TEXT NOT NULL DEFAULT 'Wamani', ""Nota"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravGastos"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravGastos"" PRIMARY KEY AUTOINCREMENT,
            ""FechaId"" INTEGER NOT NULL, ""Nombre"" TEXT NOT NULL DEFAULT '',
            ""Grupo"" TEXT NOT NULL DEFAULT 'Gastos', ""Base"" TEXT NOT NULL DEFAULT 'Por pasajero',
            ""Precio"" TEXT NOT NULL DEFAULT '0', ""Cuantos"" INTEGER NOT NULL DEFAULT 1,
            ""Dias"" INTEGER NOT NULL DEFAULT 1, ""Liberable"" INTEGER NOT NULL DEFAULT 0,
            ""EsGuia"" INTEGER NOT NULL DEFAULT 0, ""Nota"" TEXT NULL, ""AConfirmar"" TEXT NULL,
            ""Orden"" INTEGER NOT NULL DEFAULT 0,
            ""LibreGuia1"" INTEGER NOT NULL DEFAULT 0, ""LibreGuia2"" INTEGER NOT NULL DEFAULT 0,
            ""Paga"" TEXT NOT NULL DEFAULT 'Wamani', ""FueraDelReparto"" INTEGER NOT NULL DEFAULT 0,
            ""Sena"" TEXT NOT NULL DEFAULT '0', ""Saldo"" TEXT NOT NULL DEFAULT '0',
            ""FechaSena"" TEXT NULL, ""FechaSaldo"" TEXT NULL, ""Pagado"" INTEGER NOT NULL DEFAULT 0
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravExtras"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravExtras"" PRIMARY KEY AUTOINCREMENT,
            ""FechaId"" INTEGER NULL, ""Tipo"" TEXT NOT NULL DEFAULT 'Gasto',
            ""Concepto"" TEXT NOT NULL DEFAULT '', ""Monto"" TEXT NOT NULL DEFAULT '0',
            ""Fecha"" TEXT NOT NULL, ""Quien"" TEXT NOT NULL DEFAULT 'Wamani',
            ""Reparto"" INTEGER NOT NULL DEFAULT 1, ""Nota"" TEXT NULL
        );");
    db.Database.ExecuteSqlRaw(@"
        CREATE TABLE IF NOT EXISTS ""TravLiquidaciones"" (
            ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TravLiquidaciones"" PRIMARY KEY AUTOINCREMENT,
            ""FechaId"" INTEGER NOT NULL, ""Fecha"" TEXT NOT NULL,
            ""Monto"" TEXT NOT NULL DEFAULT '0', ""Nota"" TEXT NULL
        );");
    } // fin del bloque específico de SQLite

    // En Postgres: corrige las tablas que se hayan creado antes con fechas "con zona
    // horaria" (el primer deploy las creó así y rompía Salidas y Operativo).
    // Es seguro correrlo siempre: si ya están bien, no hace nada.
    if (db.Database.IsNpgsql())
    {
        ArreglarFechasPostgres(db);
        // Columnas nuevas del gasto (precio por persona + tipo) en la base de internet
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""PrecioUnitario"" numeric;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""TipoCalculo"" text NOT NULL DEFAULT 'Por persona';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""GastosExcursion"" ADD COLUMN IF NOT EXISTS ""EsProveedor"" boolean NOT NULL DEFAULT false;");
        // Descuento en pesos + motivo + menores en la reserva
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Reservas"" ADD COLUMN IF NOT EXISTS ""DescuentoMonto"" numeric NOT NULL DEFAULT 0;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Reservas"" ADD COLUMN IF NOT EXISTS ""DescuentoMotivo"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Reservas"" ADD COLUMN IF NOT EXISTS ""CantidadMenores"" integer NOT NULL DEFAULT 0;");
        // De dónde vino el cliente (noviembre 2026). Queda vacío en las reservas
        // viejas a propósito: no se puede adivinar hacia atrás.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Reservas"" ADD COLUMN IF NOT EXISTS ""Origen"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Reservas"" ADD COLUMN IF NOT EXISTS ""OrigenDetalle"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""ReservaId"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""ReservaId"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Excursiones"" ADD COLUMN IF NOT EXISTS ""EsAMedida"" boolean NOT NULL DEFAULT false;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Excursiones"" ADD COLUMN IF NOT EXISTS ""EsPersonalizada"" boolean NOT NULL DEFAULT false;");
        // La Combi de Wamani: salidas regulares en traffic alquilada, vendidas por butaca
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Excursiones"" ADD COLUMN IF NOT EXISTS ""EsCombi"" boolean NOT NULL DEFAULT false;");
        // Wamani Selecta: las experiencias de varios dias con hospedaje elegido
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Excursiones"" ADD COLUMN IF NOT EXISTS ""EsSelecta"" boolean NOT NULL DEFAULT false;");
        // Acceso limitado de un colaborador a UNA sola excursión
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Usuarios"" ADD COLUMN IF NOT EXISTS ""ExcursionesPermitidas"" text;");
        // El usuario de Canuto Trekking: entra solo a las travesias compartidas
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Usuarios"" ADD COLUMN IF NOT EXISTS ""SoloTravesias"" boolean NOT NULL DEFAULT false;");
        // Travesias: cuantos guias van, y cuantos liberaron en cada fila (diciembre 2026)
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravTravesias"" ADD COLUMN IF NOT EXISTS ""Guias"" integer NOT NULL DEFAULT 2;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravFechas"" ADD COLUMN IF NOT EXISTS ""Guias"" integer NOT NULL DEFAULT 2;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravCostos"" ADD COLUMN IF NOT EXISTS ""Liberados"" integer NOT NULL DEFAULT 0;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravReservas"" ADD COLUMN IF NOT EXISTS ""Email"" text NULL;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravGastos"" ADD COLUMN IF NOT EXISTS ""Comprobante"" text NULL;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravPagos"" ADD COLUMN IF NOT EXISTS ""Comprobante"" text NULL;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravFechas"" ADD COLUMN IF NOT EXISTS ""GuiasManual"" boolean NOT NULL DEFAULT false;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravTravesias"" ADD COLUMN IF NOT EXISTS ""Lugares"" text NULL;");
        // El sello de quien toco cada fila (ver Models/Travesias.cs).
        // TravPagos entro a la lista el 30/12/2026: era la unica tabla del modulo
        // sin firma, y justo es la de la plata que entra.
        foreach (var t in new[] { "TravCostos", "TravGastos", "TravReservas", "TravExtras", "TravPagos" })
        {
            db.Database.ExecuteSqlRaw($@"ALTER TABLE ""{t}"" ADD COLUMN IF NOT EXISTS ""QuienToco"" text NULL;");
            db.Database.ExecuteSqlRaw($@"ALTER TABLE ""{t}"" ADD COLUMN IF NOT EXISTS ""TocadoEl"" timestamp with time zone NULL;");
        }
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravGastos"" ADD COLUMN IF NOT EXISTS ""CostoId"" integer NOT NULL DEFAULT 0;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravGastos"" ADD COLUMN IF NOT EXISTS ""Liberados"" integer NOT NULL DEFAULT 0;");
        // La nota escrita en la salida, que no la pisa el molde (ver Models/Travesias.cs).
        // Arranca apagada a proposito: hoy todas las notas de los operativos son copias
        // de la plantilla, asi que la primera vez que se guarden los costos se van a
        // poner al dia solas.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""TravGastos"" ADD COLUMN IF NOT EXISTS ""NotaPropia"" boolean NOT NULL DEFAULT false;");
        // Quién movió plata: se anota una línea por cada guardado que cambia dinero
        // Libreta de alias de los proveedores (a quien transferir), agrupada por region
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""AliasProveedores"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Region"" text NOT NULL DEFAULT 'Quebrada',
                ""Nombre"" text NOT NULL DEFAULT '',
                ""Tipo"" text NULL,
                ""Alias"" text NULL,
                ""Entidad"" text NULL,
                ""Titular"" text NULL,
                ""Telefono"" text NULL,
                ""Lugar"" text NULL,
                ""Nota"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""AliasProveedores"" ADD COLUMN IF NOT EXISTS ""Entidad"" text;");
        // Las fechas ya programadas de La Combi de Wamani
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""SalidasCombi"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""ExcursionId"" integer NOT NULL,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Butacas"" integer NOT NULL DEFAULT 19,
                ""Estado"" text NOT NULL DEFAULT 'Abierta',
                ""Nota"" text NULL
            );");
        // ---------- OBJETIVOS: el tablero de trabajo de los socios ----------
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Sprints"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Nombre"" text NOT NULL DEFAULT '',
                ""Desde"" timestamp without time zone NOT NULL,
                ""Hasta"" timestamp without time zone NOT NULL,
                ""Comprometidas"" integer NOT NULL DEFAULT 0,
                ""Cerrado"" boolean NOT NULL DEFAULT false,
                ""CerradoEl"" timestamp without time zone NULL,
                ""Balance"" text NULL,
                ""CreadoEl"" timestamp without time zone NOT NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Tareas"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Titulo"" text NOT NULL DEFAULT '', ""Detalle"" text NULL,
                ""Area"" text NOT NULL DEFAULT '', ""Responsable"" text NOT NULL DEFAULT '',
                ""Apoyo"" text NULL, ""Estado"" text NOT NULL DEFAULT 'Buzón',
                ""SprintId"" integer NULL,
                ""Mes"" timestamp without time zone NULL,
                ""Limite"" timestamp without time zone NULL,
                ""EsperandoA"" text NULL, ""Arrastres"" integer NOT NULL DEFAULT 0,
                ""Orden"" integer NOT NULL DEFAULT 0,
                ""CreadaEl"" timestamp without time zone NOT NULL,
                ""CreadaPor"" text NULL,
                ""TerminadaEl"" timestamp without time zone NULL,
                ""TerminadaPor"" text NULL, ""AceptadaPor"" text NULL,
                ""AceptadaEl"" timestamp without time zone NULL,
                ""Archivada"" boolean NOT NULL DEFAULT false
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TareaMovimientos"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""TareaId"" integer NOT NULL,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Quien"" text NOT NULL DEFAULT '', ""De"" text NOT NULL DEFAULT '',
                ""A"" text NOT NULL DEFAULT '', ""Nota"" text NULL
            );");
        // La nota a mano de cada tarjeta, con su firma (ver el bloque de SQLite).
        db.Database.ExecuteSqlRaw(@"
            ALTER TABLE ""Tareas"" ADD COLUMN IF NOT EXISTS ""Nota"" text NULL;
            ALTER TABLE ""Tareas"" ADD COLUMN IF NOT EXISTS ""NotaPor"" text NULL;
            ALTER TABLE ""Tareas"" ADD COLUMN IF NOT EXISTS ""NotaEl"" timestamp without time zone NULL;
            UPDATE ""Tareas"" SET ""Nota"" = ""EsperandoA""
            WHERE ""Nota"" IS NULL AND ""EsperandoA"" IS NOT NULL;");
        // ---------- TRAVESIAS CON CANUTO TREKKING ----------
        // Tablas propias, aparte de todo el resto: esa plata es mitad de Canuto.
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravTravesias"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Nombre"" text NOT NULL DEFAULT '', ""Detalle"" text NULL,
                ""Dias"" integer NOT NULL DEFAULT 5, ""Precio"" numeric NOT NULL DEFAULT 0,
                ""Cupos"" integer NOT NULL DEFAULT 20, ""Minimo"" integer NOT NULL DEFAULT 4,
                ""Guias"" integer NOT NULL DEFAULT 2,
                ""Orden"" integer NOT NULL DEFAULT 0, ""Activa"" boolean NOT NULL DEFAULT true
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravCostos"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""TravesiaId"" integer NOT NULL, ""Nombre"" text NOT NULL DEFAULT '',
                ""Grupo"" text NOT NULL DEFAULT 'Gastos', ""Base"" text NOT NULL DEFAULT 'Por pasajero',
                ""Precio"" numeric NOT NULL DEFAULT 0, ""Cuantos"" integer NOT NULL DEFAULT 1,
                ""Dias"" integer NOT NULL DEFAULT 1, ""Liberable"" boolean NOT NULL DEFAULT false,
                ""EsGuia"" boolean NOT NULL DEFAULT false, ""Nota"" text NULL,
                ""AConfirmar"" text NULL, ""Orden"" integer NOT NULL DEFAULT 0
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravFechas"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""TravesiaId"" integer NOT NULL,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Cupos"" integer NOT NULL DEFAULT 20, ""Estado"" text NOT NULL DEFAULT 'Abierta',
                ""CerradaEl"" timestamp without time zone NULL,
                ""RendIngresos"" numeric NOT NULL DEFAULT 0, ""RendGastos"" numeric NOT NULL DEFAULT 0,
                ""RendCadaUno"" numeric NOT NULL DEFAULT 0, ""RendAjuste"" numeric NOT NULL DEFAULT 0,
                ""Nota"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravReservas"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""FechaId"" integer NOT NULL, ""Titular"" text NOT NULL DEFAULT '',
                ""Pax"" integer NOT NULL DEFAULT 1, ""PrecioPorPersona"" numeric NOT NULL DEFAULT 0,
                ""Quien"" text NOT NULL DEFAULT 'Wamani', ""Telefono"" text NULL,
                ""Nota"" text NULL, ""Creada"" timestamp without time zone NOT NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravPasajeros"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""ReservaId"" integer NOT NULL, ""NombreCompleto"" text NOT NULL DEFAULT '',
                ""Dni"" text NULL,
                ""FechaNacimiento"" timestamp without time zone NULL,
                ""Telefono"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravPagos"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""ReservaId"" integer NOT NULL, ""Tipo"" text NOT NULL DEFAULT 'Sena',
                ""Monto"" numeric NOT NULL DEFAULT 0,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Quien"" text NOT NULL DEFAULT 'Wamani', ""Nota"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravGastos"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""FechaId"" integer NOT NULL, ""Nombre"" text NOT NULL DEFAULT '',
                ""Grupo"" text NOT NULL DEFAULT 'Gastos', ""Base"" text NOT NULL DEFAULT 'Por pasajero',
                ""Precio"" numeric NOT NULL DEFAULT 0, ""Cuantos"" integer NOT NULL DEFAULT 1,
                ""Dias"" integer NOT NULL DEFAULT 1, ""Liberable"" boolean NOT NULL DEFAULT false,
                ""EsGuia"" boolean NOT NULL DEFAULT false, ""Nota"" text NULL, ""AConfirmar"" text NULL,
                ""Orden"" integer NOT NULL DEFAULT 0,
                ""LibreGuia1"" boolean NOT NULL DEFAULT false, ""LibreGuia2"" boolean NOT NULL DEFAULT false,
                ""Paga"" text NOT NULL DEFAULT 'Wamani', ""FueraDelReparto"" boolean NOT NULL DEFAULT false,
                ""Sena"" numeric NOT NULL DEFAULT 0, ""Saldo"" numeric NOT NULL DEFAULT 0,
                ""FechaSena"" timestamp without time zone NULL,
                ""FechaSaldo"" timestamp without time zone NULL,
                ""Pagado"" boolean NOT NULL DEFAULT false
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravExtras"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""FechaId"" integer NULL, ""Tipo"" text NOT NULL DEFAULT 'Gasto',
                ""Concepto"" text NOT NULL DEFAULT '', ""Monto"" numeric NOT NULL DEFAULT 0,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Quien"" text NOT NULL DEFAULT 'Wamani',
                ""Reparto"" boolean NOT NULL DEFAULT true, ""Nota"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TravLiquidaciones"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""FechaId"" integer NOT NULL,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Monto"" numeric NOT NULL DEFAULT 0, ""Nota"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Actividades"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Usuario"" text NOT NULL DEFAULT '',
                ""Nombre"" text NOT NULL DEFAULT '',
                ""Que"" text NOT NULL DEFAULT '',
                ""Detalle"" text NOT NULL DEFAULT '',
                ""ExcursionId"" integer NULL,
                ""Monto"" numeric NOT NULL DEFAULT 0,
                ""EsIngreso"" boolean NOT NULL DEFAULT false
            );");
        // Fondo del 10%: marca de los gastos que se pagan con ese fondo
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""GastosEmpresa"" ADD COLUMN IF NOT EXISTS ""DelFondo"" boolean NOT NULL DEFAULT false;");
        // Ingresos EXTRA (comisiones, alquileres, servicios sueltos)
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""IngresosExtra"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Motivo"" text NOT NULL DEFAULT 'Comisión',
                ""Descripcion"" text NOT NULL DEFAULT '',
                ""DeQuien"" text NULL,
                ""Monto"" numeric NOT NULL DEFAULT 0,
                ""Comprobante"" text NULL
            );");
        // Fondo de inversión: la plata que se aparta para crecer, guardada en dólares
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""MovimientosFondo"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Tipo"" text NOT NULL DEFAULT 'Aporte',
                ""Concepto"" text NOT NULL DEFAULT '',
                ""Quien"" text NULL,
                ""Dolares"" numeric NOT NULL DEFAULT 0,
                ""Pesos"" numeric NOT NULL DEFAULT 0,
                ""TipoCambio"" numeric NOT NULL DEFAULT 0,
                ""Comprobante"" text NULL,
                ""Nota"" text NULL
            );");
        // Control de caja: la plata contada de verdad contra lo que dice el sistema
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""ArqueosCaja"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""SaldoReal"" numeric NOT NULL DEFAULT 0,
                ""SaldoSistema"" numeric NOT NULL DEFAULT 0,
                ""Motivo"" text NOT NULL DEFAULT 'No sabemos de dónde viene',
                ""Nota"" text NULL,
                ""Comprobante"" text NULL,
                ""Ajustado"" boolean NOT NULL DEFAULT false,
                ""AjusteIngresoId"" integer NULL,
                ""AjusteGastoId"" integer NULL
            );");
        // Travesías: en qué lugar de la ruta es el hospedaje, y el grupo que duerme ahí
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""Lugar"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""Personas"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""PrecioPorPersona"" numeric;");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""EtapasExcursion"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""ExcursionId"" integer NOT NULL,
                ""Orden"" integer NOT NULL DEFAULT 1,
                ""Lugar"" text NOT NULL DEFAULT '',
                ""ProveedorId"" integer NULL,
                ""PrecioPorPersona"" numeric NOT NULL DEFAULT 0,
                ""Incluye"" text NULL
            );");

        // Noches seguidas en un mismo lugar: permite cargar "2 noches en el mismo hospedaje"
        // con una sola fila (Yungas), en vez de escribir a mano el precio de las dos noches.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""EtapasExcursion"" ADD COLUMN IF NOT EXISTS ""Noches"" integer NOT NULL DEFAULT 1;");

        // Las "etapas" dejan de ser sólo hospedaje: ahora también son los traslados, los
        // arrieros y los caballos. Todos se cuentan igual (cantidad × precio × veces).
        // Las filas que ya existían son hospedaje, que es el valor por defecto.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""EtapasExcursion"" ADD COLUMN IF NOT EXISTS ""Tipo"" text NOT NULL DEFAULT 'Hospedaje';");

        // Cuántos guías, arrieros o caballos van normalmente: los únicos que no salen de
        // una fórmula. Sirve de referencia en cada salida y para el cálculo del costo.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""EtapasExcursion"" ADD COLUMN IF NOT EXISTS ""Cantidad"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""Noches"" integer;");

        // Costos que se cuentan por CANTIDAD (arrieros, caballos, guías, traslados): no
        // salen de una fórmula, se suben y se bajan a mano en cada salida.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""GastosExcursion"" ADD COLUMN IF NOT EXISTS ""Cantidad"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""Cantidad"" integer;");

        // Nota escrita a mano al lado de cada costo de la excursión (el botón 📋)
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""GastosExcursion"" ADD COLUMN IF NOT EXISTS ""Comentario"" text;");
        // La misma nota, pero de UNA salida puntual: en el operativo, por gasto y por proveedor
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""Comentario"" text;");
        // Gastos que se pagan en dos partes: seña y saldo, cada una con su día
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""ConSena"" boolean NOT NULL DEFAULT false;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""Sena"" numeric NOT NULL DEFAULT 0;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""Saldo"" numeric NOT NULL DEFAULT 0;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""FechaSena"" timestamp without time zone;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoGastos"" ADD COLUMN IF NOT EXISTS ""FechaSaldo"" timestamp without time zone;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoProveedores"" ADD COLUMN IF NOT EXISTS ""Comentario"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""GastosEmpresa"" ADD COLUMN IF NOT EXISTS ""Comentario"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""IngresosExtra"" ADD COLUMN IF NOT EXISTS ""Comentario"" text;");
        // De qué SALIDA es un ingreso extra (los que se cargan desde el operativo)
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""IngresosExtra"" ADD COLUMN IF NOT EXISTS ""ExcursionId"" integer;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""IngresosExtra"" ADD COLUMN IF NOT EXISTS ""FechaSalida"" timestamp without time zone;");
        // Los ítems de la plantilla que se borraron a mano en una salida (para no recopiarlos)
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""OperativoSalidas"" ADD COLUMN IF NOT EXISTS ""ItemsBorrados"" text;");

        // Interesados: gente que consultó y todavía no reservó. La tabla no estaba en
        // este bloque, así que en la base de internet podía no existir.
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Interesados"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Nombre"" text NOT NULL,
                ""Telefono"" text NULL,
                ""ExcursionId"" integer NULL,
                ""Excursion"" text NOT NULL DEFAULT '',
                ""FechaDesde"" timestamp without time zone NOT NULL,
                ""FechaHasta"" timestamp without time zone NOT NULL,
                ""CreadoEl"" timestamp without time zone NOT NULL
            );");
        // La región que quiere conocer (Quebrada / Yungas / Puna / Valles). Es lo que se
        // cruza para unir a los que viajan solos; la excursión pasó a ser opcional.
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Interesados"" ADD COLUMN IF NOT EXISTS ""Region"" text NOT NULL DEFAULT '';");
        // La región de cada excursión, para cruzarla con lo que pide el interesado
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""Excursiones"" ADD COLUMN IF NOT EXISTS ""Region"" text NOT NULL DEFAULT '';");

        // Las consultas que deja la gente con el formulario de la web
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""ConsultasWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Nombre"" text NOT NULL, ""Email"" text NULL, ""Telefono"" text NULL,
                ""Tipo"" text NOT NULL, ""Mensaje"" text NOT NULL, ""Origen"" text NULL,
                ""CreadaEl"" timestamp without time zone NOT NULL,
                ""Atendida"" boolean NOT NULL DEFAULT false
            );");
        // El archivo que se puede adjuntar a una consulta
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ConsultasWeb"" ADD COLUMN IF NOT EXISTS ""ArchivoNombre"" text;");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ConsultasWeb"" ADD COLUMN IF NOT EXISTS ""ArchivoGuardado"" text;");

        // Tabla de gastos generales de la empresa (nueva; EnsureCreated no la agrega a una base ya creada)
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""GastosEmpresa"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Tipo"" text NOT NULL,
                ""Descripcion"" text NOT NULL,
                ""Monto"" numeric NOT NULL,
                ""Comprobante"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Retiros"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Quien"" text NULL,
                ""Descripcion"" text NULL,
                ""Monto"" numeric NOT NULL,
                ""Comprobante"" text NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""Aportes"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Fecha"" timestamp without time zone NOT NULL,
                ""Quien"" text NULL,
                ""Descripcion"" text NULL,
                ""Monto"" numeric NOT NULL,
                ""Comprobante"" text NULL
            );");

        // Tablas de la LANDING (contenido de la web pública)
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""ContenidoWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Whatsapp"" text NOT NULL, ""Instagram"" text NOT NULL, ""Facebook"" text NOT NULL,
                ""Linktree"" text NOT NULL, ""Email"" text NOT NULL, ""Ubicacion"" text NOT NULL,
                ""HeroTexto"" text NOT NULL, ""Quienes1"" text NOT NULL, ""Quienes2"" text NOT NULL, ""Quienes3"" text NOT NULL
            );");
        // Las opiniones de Google que se muestran en /receptivo (antes estaban escritas a mano)
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ContenidoWeb"" ADD COLUMN IF NOT EXISTS ""GooglePuntaje"" text NOT NULL DEFAULT '5,0';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ContenidoWeb"" ADD COLUMN IF NOT EXISTS ""GoogleOpiniones"" integer NOT NULL DEFAULT 19;");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""ExcursionesWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Clave"" text NOT NULL, ""Nombre"" text NOT NULL, ""Chip"" text NOT NULL,
                ""EsTravesia"" boolean NOT NULL, ""Color"" text NOT NULL, ""Foto"" text NOT NULL,
                ""Resumen"" text NOT NULL, ""Datos"" text NOT NULL, ""Itinerario"" text NOT NULL,
                ""Incluye"" text NOT NULL, ""Llevar"" text NOT NULL, ""Orden"" integer NOT NULL, ""Activa"" boolean NOT NULL
            );");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""Fotos"" text NOT NULL DEFAULT '';");
        // Wamani Selecta: la linea premium de la web
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""EsSelecta"" boolean NOT NULL DEFAULT false;");
        // Titulo propio para el buscador, aparte del nombre de la excursion
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""TituloSeo"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""ItinerarioLargo"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""FotoFicha"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""TituloSeoEn"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""TituloSeoFr"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""TituloSeoPt"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""ResumenEn"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""ResumenFr"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"ALTER TABLE ""ExcursionesWeb"" ADD COLUMN IF NOT EXISTS ""ResumenPt"" text NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""TestimoniosWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Texto"" text NOT NULL, ""Nombre"" text NOT NULL, ""Lugar"" text NOT NULL,
                ""Orden"" integer NOT NULL, ""Activo"" boolean NOT NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""IntegrantesWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Nombre"" text NOT NULL, ""Rol"" text NOT NULL, ""Bio"" text NOT NULL,
                ""Foto"" text NOT NULL, ""Orden"" integer NOT NULL
            );");
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""VideosWeb"" (
                ""Id"" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ""Titulo"" text NOT NULL, ""Descripcion"" text NOT NULL, ""Archivo"" text NOT NULL,
                ""Poster"" text NOT NULL, ""Vertical"" boolean NOT NULL, ""Orden"" integer NOT NULL, ""Activo"" boolean NOT NULL
            );");
    }

    // Un gasto del operativo sin tildar NO está pagado: no puede tener fecha de pago.
    // Hasta ahora la fecha se ponía sola con sólo tener precio, así que toda la estimación
    // copiada de la plantilla quedaba marcada como plata pagada y restaba en Finanzas y en
    // Caja sin que nadie hubiera gastado nada. Esto lo deja consistente (y como la regla
    // nueva ya no estampa fechas sin tilde, en adelante no cambia nada).
    {
        var sinTilde = db.OperativoGastos.Where(o => !o.Comprado && o.FechaPago != null).ToList();
        if (sinTilde.Count > 0)
        {
            foreach (var g in sinTilde) g.FechaPago = null;
            db.SaveChanges();
            Console.WriteLine($"[migracion] {sinTilde.Count} gastos del operativo sin tildar: se les quitó la fecha de pago.");
        }
    }

    // Gastos huérfanos: quedaron colgados de una "salida" (excursión + fecha) que no tiene
    // ninguna reserva. Pasa si se abre el operativo de una fecha equivocada, o si después
    // se borran/mueven todas las reservas de esa salida. Sólo se borran los que son
    // claramente basura: sin tildar, sin fecha de pago y sin comprobante. Si alguno tiene
    // plata o papeles cargados NO se toca, para no perder nada por las dudas.
    {
        var salidasReales = db.Reservas
            .Select(r => new { r.ExcursionId, r.FechaDesde })
            .ToList()
            .Select(x => (Exc: x.ExcursionId ?? 0, Fecha: x.FechaDesde.Date))
            .ToHashSet();

        var huerfanos = db.OperativoGastos
            .Where(o => !o.Comprado && o.FechaPago == null && o.Comprobante == null
                     && o.Sena == 0 && o.Saldo == 0)
            .ToList()
            .Where(o => !salidasReales.Contains((o.ExcursionId, o.Fecha.Date)))
            .ToList();

        if (huerfanos.Count > 0)
        {
            db.OperativoGastos.RemoveRange(huerfanos);
            db.SaveChanges();
            Console.WriteLine($"[migracion] {huerfanos.Count} gasto(s) de salidas sin reservas: borrados.");
        }
    }

    // El tipo de costo "Por guía" se unificó con "Por auto" (en Wamani el chofer es el guía).
    // Pasamos los gastos que hayan quedado como "Por guía" a "Por auto". No pierde datos.
    db.Database.ExecuteSqlRaw(
        "UPDATE \"GastosExcursion\" SET \"TipoCalculo\" = 'Por auto' WHERE \"TipoCalculo\" = 'Por guía';");

    // Carga excursiones de EJEMPLO la primera vez (editables/borrables desde la web)
    if (!db.Excursiones.Any())
    {
        db.Excursiones.AddRange(
            new Wamani.Reservas.Models.Excursion { Nombre = "Salinas Grandes + Purmamarca", PrecioPorPersona = 45000, MinimoPersonas = 2 },
            new Wamani.Reservas.Models.Excursion { Nombre = "Serranías del Hornocal", PrecioPorPersona = 40000, MinimoPersonas = 2 },
            new Wamani.Reservas.Models.Excursion { Nombre = "Quebrada de Humahuaca (día completo)", PrecioPorPersona = 55000, MinimoPersonas = 2 },
            new Wamani.Reservas.Models.Excursion { Nombre = "Travesía Laguna de los Pozuelos", PrecioPorPersona = 120000, MinimoPersonas = 4, EsTravesia = true },
            new Wamani.Reservas.Models.Excursion { Nombre = "Travesía Puna completa (varios días)", PrecioPorPersona = 320000, MinimoPersonas = 6, EsTravesia = true }
        );
        db.SaveChanges();
    }

    // "Excursión a medida": salidas armadas a pedido del cliente, sin precio de catálogo ni
    // itinerario fijo (por ejemplo llevar gente a una zona donde no hacemos salidas regulares).
    // Se crea sola una vez; después se le puede cambiar el nombre o desactivar como a cualquier
    // otra. Al elegirla en una reserva, el precio por persona se escribe siempre a mano.
    if (!db.Excursiones.Any(e => e.EsAMedida))
    {
        db.Excursiones.Add(new Wamani.Reservas.Models.Excursion
        {
            Nombre = Wamani.Reservas.Models.Excursion.NombreAMedida,
            PrecioPorPersona = 0,
            MinimoPersonas = 1,
            MaximoPersonas = 30,
            EsAMedida = true,
            Activa = true
        });
        db.SaveChanges();
    }

    // Usuario inicial para poder entrar la primera vez (después creás los reales y lo borrás)
    if (!db.Usuarios.Any())
    {
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Usuario>>();
        var admin = new Usuario { Nombre = "Admin", NombreUsuario = "admin", Activo = true };
        admin.PasswordHash = hasher.HashPassword(admin, "wamani2026");
        db.Usuarios.Add(admin);
        db.SaveChanges();
    }

    // Carga el contenido actual de la landing la primera vez (si está vacío)
    Wamani.Reservas.Services.SeedWeb.Ejecutar(db);

    // Deja cargadas las tres travesias con Canuto y sus fechas oficiales 2027.
    // Corre una sola vez: si ya hay travesias no toca nada, asi que un precio
    // corregido a mano no se vuelve a pisar en el proximo deploy.
    Wamani.Reservas.Services.TravSeed.Sembrar(db);

    // Deja el tablero de Objetivos cargado con lo que había en la planilla
    // "TAREAS DE WAMANI" del Drive. Corre una sola vez: si ya hay alguna tarea
    // no toca nada, así que lo que se mueva a mano no se pisa en el deploy.
    Wamani.Reservas.Services.ObjetivosSeed.Sembrar(db);

    // ---- La región de cada excursión, puesta una sola vez a partir del nombre ----
    //
    // La región sirve para avisar cuando alguien de Interesados que quiere, por ejemplo,
    // las Yungas, puede sumarse a una salida que ya está cargada. Las excursiones viejas
    // no la tenían, así que se adivina del nombre: es sólo un punto de partida y Lautaro
    // la puede corregir a mano en cada excursión.
    //
    // Corre UNA sola vez: si alguna excursión ya tiene región cargada, no toca nada. Las
    // que no se pueden adivinar quedan vacías a propósito (vacío = no se cruza con nadie).
    if (!db.Excursiones.Any(e => e.Region != ""))
    {
        // El orden importa: la Puna primero (Salinas Grandes y Purmamarca es Puna), y la
        // Quebrada antes que las Yungas, porque las travesías que cruzan de una a la otra
        // arrancan en la Quebrada.
        var pistas = new (string Region, string[] Palabras)[]
        {
            ("Puna",     new[] { "salinas", "puna", "susques", "cusi cusi", "pozuelos", "olaroz" }),
            ("Quebrada", new[] { "quebrada", "humahuaca", "hornocal", "tilcara", "purmamarca",
                                 "iruya", "nazareno", "uquia", "uquía", "inca cueva", "maimara",
                                 "maimará", "señoritas" }),
            ("Yungas",   new[] { "yunga", "selva", "calilegua", "san francisco", "ecolodge",
                                 "valle grande", "alto calilegua" }),
            ("Valles",   new[] { "termas de reyes", "yala", "lagunas", "jaire", "santuyoc",
                                 "lozano", "leon", "león" })
        };

        var sinRegion = db.Excursiones.ToList();
        foreach (var ex in sinRegion)
        {
            var nombre = ex.Nombre.ToLowerInvariant();
            foreach (var p in pistas)
            {
                if (p.Palabras.Any(w => nombre.Contains(w)))
                {
                    ex.Region = p.Region;
                    break;
                }
            }
        }
        if (sinRegion.Any(e => e.Region != "")) db.SaveChanges();
    }

    // ---- El cupo pasa de "2 a 15" a "2 a 12" ----
    //
    // Se decidió bajar el máximo a 12 por salida. El texto del cupo no es un número
    // en una columna: viaja escrito adentro de "Datos", el bloque que se edita a mano
    // desde el panel. Cambiarlo en el seed no alcanza, porque el seed sólo corre
    // cuando la tabla está vacía y estas excursiones ya estaban cargadas hace meses.
    // Por eso se reemplaza acá, sobre lo que ya hay guardado.
    //
    // Se agrega además la aclaración de que los grupos más grandes se consultan: no
    // queremos perder al que viene con un contingente de veinte.
    //
    // Es un reemplazo de texto puntual y se ejecuta una sola vez en los hechos: después
    // del primer arranque ya no queda ningún "2 a 15" que tocar. Si alguien vuelve a
    // escribir "2 a 15" desde el panel, el próximo despliegue se lo corrige.
    {
        var conCupoViejo = db.ExcursionesWeb.Where(x => x.Datos != null && x.Datos.Contains("2 a 15")).ToList();
        foreach (var ex in conCupoViejo)
            ex.Datos = ex.Datos!
                .Replace("2 a 15 personas", "2 a 12 personas · grupos más grandes, consultar")
                .Replace("2 a 15", "2 a 12 (grupos más grandes, consultar)");
        if (conCupoViejo.Count > 0) db.SaveChanges();
    }

    // ---- Las fotos de portada que eligió Lautaro ----
    //
    // Se revisaron una por una y se cambiaron siete. El cambio se hace sólo si la
    // excursión TODAVÍA tiene la foto anterior: así nunca pisa una que se suba después
    // desde el panel, y no se repite en el próximo despliegue (una vez cambiada, ya no
    // coincide con la vieja y la línea no hace nada).
    //
    // Las dos de Selecta tenían una foto subida desde el panel; se reemplazan por las
    // que mandó él, que son mejores.
    {
        var nuevasFotos = new (string Clave, string Vieja, string Nueva)[]
        {
            ("atardecer-en-las-salinas",            "salinas-1.webp",   "salinas-piletones.jpg"),
            ("recorriendo-la-quebrada",             "quebrada-1.webp",  "quebrada-2.webp"),
            ("ruta-de-lagunas-y-termas",            "lagunas-2.webp",   "lagunas-1.webp"),
            ("cascada-santuyoc-y-angosto-de-jaire", "santuyoc-3.webp",  "santuyoc-angosto.jpg"),
            ("conociendo-las-yungas",               "yungas-1.webp",    "hero-yungas2.webp"),
            ("tilcara-calilegua",                   "tilcara-2.webp",   "tilcara-grupo.jpg"),
            ("iruya-nazareno",                      "iruya-2.webp",     "iruya-1.webp"),
            ("especial-finca-la-fe",                "sube-401e5ca0e8224ef8ba344f19371f5c32.webp", "finca-la-fe.webp"),
            ("especial-the-canuto-glamping",        "sube-b4eb5b1749cd4700835d226db0492ffa.jpeg", "canuto-domo.jpg"),
        };
        // Cinco excursiones tenían una foto subida desde el panel (los archivos
        // "sube-…"), distinta de la del seed, así que la lista de arriba no las tocaba.
        // Estas tres se cambian igual porque la foto nueva la eligió y la mandó él
        // mirándola: la del tríptico para Salinas, el rayo del angosto para Santuyoc y
        // la del grupo en la cumbre para Tilcara. Se vuelven a guardar con el valor
        // exacto que tenían, así tampoco se repite en el próximo despliegue.
        nuevasFotos = nuevasFotos.Concat(new (string, string, string)[]
        {
            ("atardecer-en-las-salinas",            "sube-23aa033d1ed648c695e1b807682fc531.webp", "salinas-piletones.jpg"),
            ("cascada-santuyoc-y-angosto-de-jaire", "sube-32bf0def6e0547cd92dce36ebb5da904.webp", "santuyoc-angosto.jpg"),
            ("tilcara-calilegua",                   "sube-a19c231cac9444f1a48c8344af6a62f5.webp", "tilcara-grupo.jpg"),
        }).ToArray();

        var cambio = false;
        foreach (var (cl, vieja, nueva) in nuevasFotos)
        {
            var ex = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == cl);
            if (ex == null) continue;
            var actual = (ex.Foto ?? "").Replace("/web/img/", "").Trim();
            if (actual != vieja) continue;      // ya la cambiaron, o es otra: no se toca
            ex.Foto = nueva;
            cambio = true;
        }
        if (cambio) db.SaveChanges();
    }

    // ---- Conociendo la Quebrada: 3 días y 2 noches por la Quebrada y la Puna ----
    //
    // Se da de alta acá y no a mano desde el panel para que quede escrita en el
    // repositorio, como el resto del contenido inicial. Sólo se crea si todavía no
    // existe: una vez dada de alta, este bloque no vuelve a tocarla nunca, así manda
    // lo que se edite después desde el panel.
    //
    // Se mete JUSTO DESPUÉS de "Recorriendo la Quebrada" (la de un día), que es su
    // pariente más cercano en la lista, corriendo un lugar a las que venían después.
    if (!db.ExcursionesWeb.Any(x => x.Clave == "conociendo-la-quebrada"))
    {
        var hermana = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "recorriendo-la-quebrada");
        var ordenNueva = (hermana?.Orden ?? 100) + 1;
        foreach (var post in db.ExcursionesWeb.Where(x => x.Orden >= ordenNueva).ToList())
            post.Orden += 1;
        db.ExcursionesWeb.Add(new Wamani.Reservas.Models.ExcursionWeb
        {
            Clave      = "conociendo-la-quebrada",
            Nombre     = "Conociendo la Quebrada",
            Chip       = "3 días y 2 noches",
            EsTravesia = false,
            EsSelecta  = false,
            Color      = "138,62,66",
            Foto       = "cq-inca-cueva-cabra.webp",
            FotoFicha  = "hero-quebrada.webp",
            Fotos      = string.Join("\n", new[]
            {
                "cq-inca-cueva-cabra.webp",
                "hero-quebrada.webp",
                "cq-purmamarca.webp",
                "cq-inca-cueva.webp",
                "quebrada-3.webp"
            }),
            Resumen    = "Tres días por la Quebrada y la Puna: el atardecer en Salinas Grandes, los senderos de Inca Cueva y las montañas multicolores del Hornocal. Dos noches en Purmamarca y Humahuaca, todo resuelto.",
            TituloSeo  = "Quebrada en 3 días: Salinas Grandes, Inca Cueva y Hornocal",
            Datos      = string.Join("\n", new[]
            {
                "🗓️ 3 días / 2 noches",
                "🚌 Salida 9:30 · San Salvador de Jujuy",
                "👥 2 a 12 personas",
                "🥾 Dificultad media/baja · hasta más de 4.000 msnm"
            }),
            ItinerarioLargo = string.Join("\n", new[]
            {
                "Día 1 · Purmamarca y Salinas Grandes",
                "9:30 h · Salida desde San Salvador de Jujuy por la Ruta Nacional 9",
                "Mirador del Cerro de los Siete Colores, con las vistas panorámicas de Purmamarca (20 a 30 minutos)",
                "Paseo de los Colorados y tiempo libre en el pueblo, entre artesanías y calles de adobe (2 a 2 horas y media) · almuerzo libre",
                "Ascenso por la Cuesta de Lipán con paradas panorámicas y visita al Mirador Alto El Morado",
                "Salinas Grandes: recorrido guiado por el salar, los Ojos del Salar y la extracción tradicional de la sal, con merienda al atardecer (2 a 3 horas)",
                "Noche en Purmamarca, con cena de comida regional",
                "Día 2 · Inca Cueva y Humahuaca",
                "8:00 h · Salida desde Purmamarca hacia Inca Cueva (entre una hora y media y dos horas de viaje)",
                "Caminata con guías locales por la primera parte del circuito, con los relatos sobre la historia del lugar y las culturas que lo habitaron",
                "Almuerzo regional preparado en el lugar por los propios anfitriones",
                "Segunda parte del circuito: las formaciones geológicas y los paisajes del paraje",
                "17:00 h · Llegada a Humahuaca, tarde libre para recorrer el pueblo y noche ahí · cena libre",
                "Día 3 · Quebrada de las Señoritas y Hornocal",
                "8:30 h · Salida desde Humahuaca hacia Uquía",
                "Quebrada de las Señoritas: trekking guiado entre formaciones rojizas y senderos de montaña (2 a 3 horas, dificultad moderada)",
                "Almuerzo libre en Humahuaca",
                "Serranía del Hornocal: ascenso al mirador del Cerro de los Catorce Colores, a más de 4.000 msnm (1 hora y media a 2 horas)",
                "19:00 a 19:30 h · Regreso a San Salvador de Jujuy"
            }),
            Itinerario = string.Join("\n", new[]
            {
                "Día 1 · Purmamarca y Salinas Grandes",
                "Día 2 · Inca Cueva y Humahuaca",
                "Día 3 · Quebrada de las Señoritas y Serranía del Hornocal"
            }),
            Incluye    = string.Join("\n", new[]
            {
                "Traslados durante todo el circuito",
                "2 noches de alojamiento: Purmamarca y Humahuaca",
                "Recorrido guiado y merienda al atardecer en Salinas Grandes",
                "Guías locales y almuerzo regional en Inca Cueva",
                "Trekking guiado en la Quebrada de las Señoritas",
                "Entradas a la Quebrada de las Señoritas y al Hornocal",
                "Cena de comida regional del día 1",
                "Snacks y refrigerio durante los traslados"
            }),
            Llevar     = "Calzado cómodo para trekking, ropa cómoda para caminar, abrigo para la tarde y la noche, protector solar, anteojos de sol, gorra o sombrero, botella de agua reutilizable y cámara o celular para las fotos. No están incluidos los almuerzos de los días 1 y 3, la cena del día 2 en Humahuaca ni los gastos personales.",
            Orden      = ordenNueva,
            Activa     = true
        });
        db.SaveChanges();
    }

    // ---- Conociendo la Quebrada: itinerario corto en la ventana, largo en la página ----
    //
    // Nació con un solo itinerario, el detallado, y ése se veía en los dos lados. En la
    // ventana que se abre desde la portada era un paredón de veinte renglones: ahí el
    // itinerario se mira de un vistazo, no se lee. Queda uno por día en la ventana y el
    // detalle completo en la página propia.
    //
    // La portada de la página completa pasa a ser el Hornocal: la foto de la cabra es
    // vertical y en esa página la tapa va a todo el ancho, así que quedaba chica en el
    // medio. En la tarjeta y en la ventana sigue estando la cabra.
    //
    // Corre una sola vez: después de este arranque ya no está vacío y no vuelve a tocar
    // nada de lo que se edite desde el panel.
    {
        var cq = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "conociendo-la-quebrada");
        if (cq != null && string.IsNullOrWhiteSpace(cq.ItinerarioLargo))
        {
            cq.ItinerarioLargo = cq.Itinerario;
            cq.Itinerario = string.Join("\n", new[]
            {
                "Día 1 · Purmamarca y Salinas Grandes",
                "Día 2 · Inca Cueva y Humahuaca",
                "Día 3 · Quebrada de las Señoritas y Serranía del Hornocal"
            });
            if (string.IsNullOrWhiteSpace(cq.FotoFicha)) cq.FotoFicha = "hero-quebrada.webp";
            db.SaveChanges();
        }
    }

    // ---- Inca Cueva Express: 2 días y 1 noche, arte rupestre y refugio ----
    //
    // Misma idea que la de Conociendo la Quebrada: se da de alta desde acá para que
    // quede escrita en el repositorio, y sólo si todavía no existe. Después manda el
    // panel. Entra justo después de Conociendo la Quebrada, que es su vecina en la
    // Quebrada de Humahuaca.
    if (!db.ExcursionesWeb.Any(x => x.Clave == "inca-cueva-express"))
    {
        var vecina = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "conociendo-la-quebrada");
        var ordenIce = (vecina?.Orden ?? 100) + 1;
        foreach (var post in db.ExcursionesWeb.Where(x => x.Orden >= ordenIce).ToList())
            post.Orden += 1;
        db.ExcursionesWeb.Add(new Wamani.Reservas.Models.ExcursionWeb
        {
            Clave      = "inca-cueva-express",
            Nombre     = "Inca Cueva Express",
            Chip       = "2 días y 1 noche",
            EsTravesia = false,
            EsSelecta  = false,
            Color      = "148,74,56",
            Foto       = "inca-cueva-oasis.webp",
            FotoFicha  = "inca-cueva-ventana.webp",
            Fotos      = string.Join("\n", new[]
            {
                "inca-cueva-oasis.webp",
                "inca-cueva-cartel.webp",
                "inca-cueva-ventana.webp",
                "inca-cueva-refugio.webp",
                "inca-cueva-pared.webp"
            }),
            Resumen    = "Dos días en la Quebrada para conocer las pinturas rupestres más antiguas de Jujuy, con picada gourmet en el Oasis y una noche en el refugio de una familia local.",
            TituloSeo  = "Inca Cueva Express: arte rupestre y noche en el refugio",
            Datos      = string.Join("\n", new[]
            {
                "🗓️ 2 días / 1 noche",
                "🚌 Salida 8:00 · San Salvador de Jujuy",
                "👥 2 a 12 personas",
                "🥾 Dificultad moderada · 3.600 msnm aprox."
            }),
            Itinerario = string.Join("\n", new[]
            {
                "Día 1 · Inca Cueva: pinturas rupestres, el Oasis y La Ventana",
                "Día 2 · Trekking por el entorno y mirador de Maimará"
            }),
            ItinerarioLargo = string.Join("\n", new[]
            {
                "Día 1 · Inca Cueva: pinturas rupestres, el Oasis y La Ventana",
                "8:00 h · Salida desde San Salvador de Jujuy, desde un punto coordinado de antemano",
                "10:30 h · Llegada e inicio del trekking: caminata hasta la cueva (3 km, 1 h 30 aprox.), donde nos recibe el guía local",
                "12:00 h · Recorrido guiado por Inca Cueva: la historia del lugar, sus pinturas rupestres y el entorno natural",
                "13:30 h · Picada gourmet en el Oasis",
                "14:30 h · Caminata a La Ventana, con paradas para contemplar el paisaje",
                "17:00 h · Llegada al refugio, merienda y tiempo libre",
                "20:30 h · Cena regional y noche en el refugio",
                "Día 2 · Trekking y mirador de Maimará",
                "7:30 h · Desayuno en el refugio",
                "9:00 h · Trekking por el entorno de Inca Cueva con el guía local (3 h aprox., según el ritmo del grupo y el estado del sendero)",
                "12:00 h · Fin del trekking y almuerzo en el refugio, junto con los anfitriones",
                "Por la tarde · Regreso con parada en el mirador de Maimará, para contemplar la Paleta del Pintor",
                "19:00 h · Llegada a San Salvador de Jujuy, aprox."
            }),
            Incluye    = string.Join("\n", new[]
            {
                "Traslados desde y hasta San Salvador de Jujuy",
                "1 noche de alojamiento en el refugio de Inca Cueva",
                "Recorrido por Inca Cueva con guía local",
                "Caminata a La Ventana y trekking de la segunda jornada",
                "Picada gourmet en el Oasis",
                "Merienda y cena del día 1",
                "Desayuno y almuerzo del día 2",
                "Parada en el mirador de Maimará",
                "Snacks y refrigerios durante el traslado",
                "Acompañamiento, asistencia y botiquín de primeros auxilios"
            }),
            Llevar     = "Calzado de trekking con buena adherencia, ropa cómoda, abrigo para la tarde y la noche, campera de lluvia, protector solar, anteojos de sol, gorra o sombrero, 2 litros de agua, linterna y mochila pequeña (consultanos por el alquiler). No están incluidas las bebidas en las comidas ni los gastos personales.",
            Orden      = ordenIce,
            Activa     = true
        });
        db.SaveChanges();
    }

    // ---- Inca Cueva Express: dos fotos más en la galería ----
    //
    // Las eligió Lautaro mirando la galería ya publicada: el cartel de la rueda que
    // marca los 3 km va segunda, apenas después del Oasis, y el refugio visto de lejos
    // va cuarta. Quedan intercaladas entre las que ya estaban, no al final.
    //
    // Se cambia sólo si la galería es TODAVÍA la de tres que se cargó al darla de alta:
    // así no pisa nada de lo que se suba después desde el panel, y no se repite en el
    // próximo despliegue.
    {
        var ice = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "inca-cueva-express");
        var galeriaVieja = string.Join("\n", new[]
        {
            "inca-cueva-oasis.webp",
            "inca-cueva-ventana.webp",
            "inca-cueva-pared.webp"
        });
        if (ice != null && (ice.Fotos ?? "").Replace("\r", "").Trim() == galeriaVieja)
        {
            ice.Fotos = string.Join("\n", new[]
            {
                "inca-cueva-oasis.webp",
                "inca-cueva-cartel.webp",
                "inca-cueva-ventana.webp",
                "inca-cueva-refugio.webp",
                "inca-cueva-pared.webp"
            });
            db.SaveChanges();
        }
    }

    // ---- Especial La Sala: Wamani Selecta en Lozano, 3 días y 2 noches ----
    //
    // La Sala de Yolanda: posta del Camino Real desde 1775, la misma familia hace siete
    // generaciones. Entra en la línea Selecta, así que no lleva paleta propia: queda
    // con el verde oscuro, que es parte de lo que distingue a esa línea.
    //
    // Como las otras, sólo se crea si todavía no existe. Después manda el panel.
    if (!db.ExcursionesWeb.Any(x => x.Clave == "especial-la-sala"))
    {
        var vecinaSala = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "especial-finca-la-fe");
        var ordenSala = (vecinaSala?.Orden ?? 100) + 1;
        foreach (var post in db.ExcursionesWeb.Where(x => x.Orden >= ordenSala).ToList())
            post.Orden += 1;
        db.ExcursionesWeb.Add(new Wamani.Reservas.Models.ExcursionWeb
        {
            Clave      = "especial-la-sala",
            Nombre     = "Especial La Sala",
            Chip       = "3 días y 2 noches",
            EsTravesia = false,
            EsSelecta  = true,
            Color      = "58,110,90",
            Foto       = "la-sala-aerea.webp",
            FotoFicha  = "la-sala-aerea.webp",
            Fotos      = string.Join("\n", new[]
            {
                "la-sala-aerea.webp",
                "la-sala-casa.webp",
                "la-sala-patio.webp",
                "la-sala-habitacion.webp",
                "la-sala-comedor.webp",
                "la-sala-parque.webp"
            }),
            Resumen    = "Tres días con una casa como centro: La Sala de Yolanda, posta del Camino Real desde 1775 en Lozano. Jaire, Yala, Purmamarca y las Salinas, y cada tarde de vuelta al parque con llamas, lagunas y piano.",
            TituloSeo  = "La Sala de Lozano: 3 días en una casona de 1775, Jujuy",
            Datos      = string.Join("\n", new[]
            {
                "🗓️ 3 días / 2 noches",
                "🚌 Salida 9:30 · San Salvador de Jujuy",
                "👥 Grupos reducidos · posibilidad de tomar la casa en exclusiva",
                "🥾 Dificultad media/baja · de 1.600 a más de 4.000 msnm"
            }),
            Itinerario = string.Join("\n", new[]
            {
                "DÍA 01 —",
                "09:30 h · Salida desde San Salvador de Jujuy",
                "Trekking · Angosto de Jaire, entre paredones y cursos de agua",
                "Circuito · Lagunas de Yala: Comedero, Rodeo y Desaguadero",
                "18:00 h · Llegada a La Sala: parque, lagunas, puente colgante y llamas",
                "Cena · Mesa larga y la historia de la casa, al piano",
                "DÍA 02 —",
                "Desayuno · Junto al piano del comedor",
                "Visita · Purmamarca: Cerro de los Siete Colores y Paseo de los Colorados",
                "Almuerzo regional · Purmamarca",
                "Ascenso · Cuesta de Lipán y Salinas Grandes",
                "Regreso a Lozano · Segunda cena y hogar a leña",
                "DÍA 03 —",
                "Desayuno sin horario · En la galería",
                "Recorrido · La casona de la Niña Yolanda, sus muebles y su parque",
                "Almuerzo de despedida · Mesa larga de La Sala",
                "Por la tarde · Regreso a San Salvador de Jujuy"
            }),
            ItinerarioLargo = string.Join("\n", new[]
            {
                "Día 1 · Angosto de Jaire y Lagunas de Yala",
                "9:30 h · Encuentro y salida desde San Salvador de Jujuy, con traslado hacia Jaire",
                "Trekking guiado por el Angosto de Jaire, entre paredones de roca y cursos de agua, con interpretación del entorno y tiempo para fotografías",
                "Circuito por las Lagunas de Yala — Comedero, Rodeo y Desaguadero —, con las caminatas ajustadas al estado de los accesos y a las condiciones del día. Dificultad media/baja",
                "Cerca de las 18 h · Llegada a Lozano, donde nos reciben los dueños de la casa. Check-in y el resto de la tarde en el parque: las dos lagunas, el puente colgante, la cascada y las llamas",
                "Cena en la mesa larga del comedor, compartida con los demás huéspedes, y después la historia de la casona contada por la familia, con la Zamba de Lozano sonando en el piano donde se estrenó",
                "Día 2 · Purmamarca y Salinas Grandes",
                "Desayuno en La Sala, junto al piano del comedor, y salida temprano hacia la Quebrada de Humahuaca",
                "Purmamarca por la mañana: Cerro de los Siete Colores, Paseo de los Colorados y mirador El Porito",
                "Almuerzo en Purmamarca, en el restaurante de uno de los hoteles del pueblo, con mesa reservada para el grupo",
                "Ascenso panorámico por la Cuesta de Lipán hacia la Puna, con paradas en los miradores",
                "Visita guiada al salar: el proceso de extracción de la sal y los Ojos del Salar, sujetos al acceso y a la disponibilidad local",
                "Entre las 18 y las 19 h · Regreso a Lozano bajando la cuesta con luz, sin manejar de noche en altura",
                "Segunda cena en La Sala y tiempo en la sala de estar, con el hogar a leña encendido si la noche acompaña",
                "Día 3 · La casa de la Niña Yolanda",
                "Desayuno sin horario, en la galería o junto al piano",
                "La mañana para recorrer La Sala con calma: los ambientes que conserva la familia, los muebles originales, el filtro de agua colonial de la galería, las partituras y las fotografías de la Niña Yolanda",
                "El parque: las dos lagunas, el puente colgante, la cascada y los árboles históricos. Avistaje de aves — picaflores, tucanes y martines pescadores — para el que madrugue",
                "Pileta de temporada, galerías y patio interno, sin programa y sin horarios",
                "Almuerzo de despedida en la mesa larga, con la cocina de la casa",
                "Por la tarde · Traslado de regreso a San Salvador de Jujuy"
            }),
            Incluye    = string.Join("\n", new[]
            {
                "Traslado ida y vuelta desde San Salvador de Jujuy",
                "Todos los traslados durante los tres días",
                "Dos noches en La Sala, con desayuno",
                "Dos almuerzos: día 2 en Purmamarca y día 3 en La Sala",
                "Dos cenas en la mesa larga de La Sala",
                "Guía de Wamani para todas las actividades",
                "Snacks y refrigerio durante los traslados",
                "Seguro para pasajeros y asistencia permanente",
                "Botiquín de primeros auxilios y coordinación única de principio a fin"
            }),
            Llevar     = "Calzado cómodo para caminatas, campera rompeviento y abrigo (la Puna es fría aun en verano), ropa cómoda y muda de recambio, gorro para el sol, anteojos de sol y protector solar, mochila pequeña y recipiente para agua, elementos de higiene personal, binoculares si te interesan las aves del parque y traje de baño en temporada de pileta. No están incluidas las bebidas de los almuerzos y las cenas; el almuerzo del día 1 se resuelve en el recorrido de Jaire y Yala.",
            Orden      = ordenSala,
            Activa     = true
        });
        db.SaveChanges();
    }

    // ---- Especial La Sala: el folleto final (11/11/2026) ----
    //
    // El contenido se cargó con un itinerario que después cambió: Jaire estaba el día 1
    // junto a Yala, y el día 3 terminaba con el almuerzo. El folleto definitivo mueve
    // Jaire a la tarde del día 3 y suma las Termas de Reyes al día 1 — el almuerzo en el
    // restaurante del hotel y el piletón termal privado, que es el tercer almuerzo del
    // programa y hay que declararlo en "incluye".
    //
    // Se corrige acá y no a mano porque la excursión ya está publicada. La condición
    // mira el itinerario viejo: corre una sola vez y nunca pisa una edición posterior
    // hecha desde el panel.
    var salaVieja = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "especial-la-sala"
                        && x.ItinerarioLargo.Contains("Día 1 · Angosto de Jaire"));
    if (salaVieja != null)
    {
        salaVieja.Resumen = "Tres días con una casa como centro: La Sala de Yolanda, posta del Camino Real desde 1775 en Lozano. Las Lagunas de Yala y las Termas de Reyes, Purmamarca y las Salinas, y el Angosto de Jaire para cerrar, con las dos tardes de vuelta al parque con llamas, lagunas y piano.";
        salaVieja.Datos = string.Join("\n", new[]
        {
            "🗓️ 3 días / 2 noches",
            "🚌 Salida 9:00 · San Salvador de Jujuy",
            "👥 Grupos reducidos · posibilidad de tomar La Sala en exclusiva",
            "🥾 Dificultad media/baja · de 1.600 a más de 4.000 msnm"
        });
        salaVieja.Itinerario = string.Join("\n", new[]
        {
            "DÍA 01 —",
            "09:00 h · Salida desde San Salvador de Jujuy por la Ruta Provincial 4",
            "Circuito · Lagunas de Yala: Comedero, Rodeo y Desaguadero",
            "Almuerzo · Restaurante del Hotel Spa Termas de Reyes",
            "Piletón termal · Pileta climatizada privada, con aguas que brotan a 45 °C",
            "18:00 h · Llegada a La Sala: parque, lagunas, puente colgante y llamas",
            "Cena · Mesa larga, menú único y la historia de la casa",
            "DÍA 02 —",
            "Desayuno · En La Sala, junto al piano del comedor",
            "Visita · Purmamarca: Cerro de los Siete Colores y Paseo de los Colorados",
            "Almuerzo regional · Purmamarca",
            "Ascenso · Cuesta de Lipán y Salinas Grandes",
            "Regreso a Lozano · Segunda cena y hogar a leña",
            "DÍA 03 —",
            "Desayuno · En la galería",
            "La mañana · La casona de la Niña Yolanda, sus muebles y su parque",
            "Almuerzo de despedida · Mesa larga de La Sala",
            "Trekking · Angosto de Jaire, entre paredones y cursos de agua",
            "Por la tarde · Regreso a San Salvador de Jujuy"
        });
        salaVieja.ItinerarioLargo = string.Join("\n", new[]
        {
            "Día 1 · Lagunas de Yala y Termas de Reyes",
            "9:00 h · Encuentro y salida desde San Salvador de Jujuy por la Ruta Provincial 4, rumbo a las Lagunas de Yala",
            "Lagunas de Yala — Comedero, Rodeo y Desaguadero —, con senderos de dificultad baja y tiempo libre a orillas del agua, ajustando las caminatas al estado de los accesos y a las condiciones del día",
            "Almuerzo en el restaurante del Hotel Spa Termas de Reyes",
            "Piletón termal privado del hotel: pileta climatizada, con aguas que brotan a 45 °C",
            "Salida del hotel a media tarde. Cerca de las 18 h · Llegada a Lozano, donde nos reciben los dueños de La Sala de Yolanda. Check-in y el resto de la tarde en el parque: las dos lagunas, el puente colgante, la cascada y las llamas, sin volver a subir a la camioneta",
            "Cena en la mesa larga del comedor, compartida con los demás huéspedes de La Sala: la comida casera que es la marca de la casa, con menú único, música de fondo y a la luz de las velas. Después, la historia de La Sala contada por la familia",
            "Día 2 · Purmamarca y Salinas Grandes",
            "Desayuno en La Sala y salida temprano hacia la Quebrada de Humahuaca, con llegada a Purmamarca durante la mañana",
            "Purmamarca: Cerro de los Siete Colores, Paseo de los Colorados y mirador El Porito",
            "Almuerzo en Purmamarca, en el restaurante de uno de los hoteles del pueblo: cocina regional de muy buen nivel, con mesa reservada para el grupo",
            "Ascenso panorámico por la Cuesta de Lipán hacia la Puna, con paradas en los miradores",
            "Visita guiada al salar: el proceso de extracción de la sal y los Ojos del Salar, sujetos al acceso y a la disponibilidad local. Caminatas de baja dificultad en un recorrido de gran altura",
            "Entre las 18 y las 19 h · Regreso a Lozano bajando la cuesta con luz, sin manejar de noche en altura",
            "Segunda cena en La Sala, con menú único, y tiempo en la sala de estar, con el hogar a leña encendido si la noche acompaña",
            "Día 3 · La Sala de Yolanda y el Angosto de Jaire",
            "Desayuno y la mañana para recorrer La Sala con calma: los ambientes que conserva la familia, los muebles originales, el filtro de agua colonial de la galería, las partituras y las fotografías de la Niña Yolanda",
            "El recorrido por La Sala y su historia, contado por la familia Carenzo",
            "El parque: las dos lagunas, el puente colgante, la cascada y los árboles históricos. Avistaje de aves — picaflores, tucanes y martines pescadores — para el que madrugue",
            "Pileta de temporada, galerías y patio interno, sin programa hasta el almuerzo",
            "Almuerzo de despedida en la mesa larga, con el menú único de La Sala",
            "Por la tarde · Angosto de Jaire: trekking guiado entre paredones de roca y cursos de agua, con interpretación del entorno natural y tiempo libre para fotografías. Dificultad media/baja",
            "Desde Jaire, regreso a San Salvador de Jujuy"
        });
        salaVieja.Incluye = string.Join("\n", new[]
        {
            "Traslado ida y vuelta desde San Salvador de Jujuy",
            "Todos los traslados durante los tres días",
            "Dos noches en La Sala de Yolanda, con desayuno",
            "Tres almuerzos: día 1 en el Hotel Termas de Reyes, día 2 en Purmamarca y día 3 en La Sala",
            "Piletón termal del Hotel Spa Termas de Reyes",
            "Dos cenas en la mesa larga de La Sala, con menú único",
            "Guía de Wamani para todas las actividades",
            "Snacks y refrigerio durante los traslados",
            "Seguro para pasajeros y asistencia permanente",
            "Botiquín de primeros auxilios y coordinación única de principio a fin"
        });
        salaVieja.Llevar = "Calzado cómodo para caminatas, campera rompeviento y abrigo (la Puna es fría aun en verano), ropa cómoda y muda de recambio, gorro para el sol, anteojos de sol y protector solar, mochila pequeña de marcha y recipiente para agua, elementos de higiene personal, binoculares si te interesan las aves del parque, y traje de baño: el piletón termal del día 1 y la pileta de temporada de La Sala. No incluye las bebidas de los almuerzos y las cenas, que quedan a cargo de cada pasajero; las comidas en La Sala de Yolanda son de menú único, no a la carta.";
        // La foto del piletón del Hotel Spa Termas de Reyes, que es del día 1 y no de la
        // casa: va última en la galería para que las de La Sala sigan abriendo.
        if (!salaVieja.Fotos.Contains("la-sala-pileton.webp"))
            salaVieja.Fotos = salaVieja.Fotos.TrimEnd() + "\nla-sala-pileton.webp";
        db.SaveChanges();
    }

    // ---- La foto del piletón va quinta (pedido de Lautaro, 11/11/2026) ----
    //
    // Se había sumado al final de la galería. En el quinto lugar queda después de las
    // cuatro de la casa y antes del parque, que es donde el que desliza todavía está
    // mirando. Corre una sola vez: la condición pide que siga siendo la última.
    var salaFotos = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "especial-la-sala"
                        && x.Fotos.EndsWith("la-sala-pileton.webp"));
    if (salaFotos != null)
    {
        var fotosSala = salaFotos.Fotos.Replace("\r", "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        fotosSala.Remove("la-sala-pileton.webp");
        fotosSala.Insert(Math.Min(4, fotosSala.Count), "la-sala-pileton.webp");
        salaFotos.Fotos = string.Join("\n", fotosSala);
        db.SaveChanges();
    }

    // ---- Conociendo la Quebrada: la foto 1 y la 2 cambian de lugar (11/11/2026) ----
    //
    // Pasa a abrir con el Hornocal (`hero-quebrada.webp`, apaisada) y la cabra entre las
    // rocas queda segunda. La tapa de la página completa ya era el Hornocal, así que
    // ahora la tarjeta y la página muestran lo mismo. Corre una sola vez: la condición
    // pide que la tarjeta siga siendo la foto vieja.
    var cqFoto = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == "conociendo-la-quebrada"
                     && x.Foto == "cq-inca-cueva-cabra.webp");
    if (cqFoto != null)
    {
        var fotosCq = cqFoto.Fotos.Replace("\r", "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        fotosCq.Remove("hero-quebrada.webp");
        fotosCq.Insert(0, "hero-quebrada.webp");
        cqFoto.Fotos = string.Join("\n", fotosCq);
        cqFoto.Foto  = "hero-quebrada.webp";
        db.SaveChanges();
    }

    // ---- Título y descripción en inglés, francés y portugués (11/11/2026) ----
    //
    // Sin esto, las direcciones ?lang=en/fr/pt salían con el título castellano y se
    // declaraban copias de la española: Google indexaba una sola. Cargados acá, cada
    // idioma pasa a ser una página propia, con su canonical y su hreflang.
    //
    // Sólo rellena lo que está vacío, así que corre una vez y nunca pisa lo que se
    // edite después desde el panel. Los nombres propios no se traducen.
    var seoPorIdioma = new Dictionary<string, string[]>
    {
        ["cascada-santuyoc-y-angosto-de-jaire"] = new[]
        {
            "Santuyoc Waterfall and Angosto de Jaire, with lunch",
            "A full day to the Santuyoc waterfall and the Angosto de Jaire, with lunch at Canuto Glamping. Small groups, local guides and everything arranged.",
            "Cascade Santuyoc et Angosto de Jaire, déjeuner inclus",
            "Une journée complète à la cascade de Santuyoc et à l'Angosto de Jaire, avec déjeuner au Canuto Glamping. Petits groupes et guides locaux.",
            "Cachoeira Santuyoc e Angosto de Jaire, com almoço",
            "Um dia completo na cachoeira de Santuyoc e no Angosto de Jaire, com almoço no Canuto Glamping. Grupos pequenos e guias locais."
        },
        ["conociendo-la-quebrada"] = new[]
        {
            "Quebrada in 3 days: Salinas Grandes and Hornocal",
            "Three days through the Quebrada and the Puna: sunset on the Salinas Grandes salt flats, the Inca Cueva trails and the colours of the Hornocal.",
            "La Quebrada en 3 jours : Salinas Grandes et Hornocal",
            "Trois jours dans la Quebrada et la Puna : le coucher de soleil sur les salines, les sentiers d'Inca Cueva et les couleurs du Hornocal.",
            "Quebrada em 3 dias: Salinas Grandes e Hornocal",
            "Três dias pela Quebrada e pela Puna: o pôr do sol nas Salinas Grandes, as trilhas de Inca Cueva e as montanhas coloridas do Hornocal."
        },
        ["inca-cueva-express"] = new[]
        {
            "Inca Cueva Express: rock art and a night in a refuge",
            "Two days in the Quebrada to see the oldest rock paintings in Jujuy, with a gourmet platter at the Oasis and a night in a family-run refuge.",
            "Inca Cueva Express : art rupestre et nuit en refuge",
            "Deux jours dans la Quebrada pour découvrir les plus anciennes peintures rupestres de Jujuy, avec une planche gourmande à l'Oasis et une nuit en refuge.",
            "Inca Cueva Express: arte rupestre e noite no refúgio",
            "Dois dias na Quebrada para conhecer as pinturas rupestres mais antigas de Jujuy, com tábua gourmet no Oasis e uma noite no refúgio de uma família."
        },
        ["termas-de-jordan"] = new[]
        {
            "Jordán Hot Springs, Jujuy: day trip with transfer",
            "A full day at the Río Jordán hot springs, in the Jujuy valley. Return transfer, entrance, local guide and insurance. Small groups, all arranged.",
            "Thermes de Jordán, Jujuy : journée avec transfert",
            "Une journée complète aux thermes du Río Jordán, dans la vallée de Jujuy. Transfert aller-retour, entrée, guide local et assurance. Petits groupes.",
            "Termas de Jordán, Jujuy: um dia com transfer",
            "Um dia completo nas termas do Río Jordán, no vale de Jujuy. Transfer ida e volta, entrada, guia local e seguro. Grupos pequenos e tudo resolvido."
        },
        ["ruta-de-lagunas-y-termas"] = new[]
        {
            "Yala Lagoons and Termas de Reyes: entry included",
            "The Yala lagoons, the La Horqueta waterfall and the Termas de Reyes hot springs in a day. Transfer, spa entrance and a gourmet platter. Local guide.",
            "Lagunes de Yala et Termas de Reyes : entrée incluse",
            "Les lagunes de Yala, la cascade La Horqueta et les thermes de Reyes en une journée. Transfert, entrée aux thermes et planche gourmande. Guide local.",
            "Lagoas de Yala e Termas de Reyes: entrada incluída",
            "As lagoas de Yala, a cachoeira La Horqueta e as Termas de Reyes em um dia. Transfer, entrada nas termas e tábua gourmet. Guia local."
        },
        ["humahuaca-yungas"] = new[]
        {
            "Humahuaca to the Yungas, 5 days: transfer and lodging",
            "Five days from the Quebrada to the Yungas: transfer from San Salvador, four nights of lodging, breakfasts and dinners, and entrance to the Hornocal.",
            "De Humahuaca aux Yungas, 5 jours : transfert et nuits",
            "Cinq jours de la Quebrada aux Yungas : transfert depuis San Salvador, quatre nuits d'hébergement, petits-déjeuners et dîners, et entrée au Hornocal.",
            "De Humahuaca às Yungas, 5 dias: transfer e hospedagem",
            "Cinco dias da Quebrada às Yungas: transfer desde San Salvador, quatro noites de hospedagem, cafés da manhã e jantares, e entrada ao Hornocal."
        },
        ["atardecer-en-las-salinas"] = new[]
        {
            "Sunset at Salinas Grandes: transfer, entry and snack",
            "The Salinas Grandes salt flats at sunset, with a guided walk on the salar, entrance and a gourmet snack. Return transfer from San Salvador de Jujuy.",
            "Coucher de soleil aux Salinas Grandes : transfert inclus",
            "Les salines de Salinas Grandes au coucher du soleil, avec visite guidée du salar, entrée et goûter gourmand. Transfert depuis San Salvador de Jujuy.",
            "Pôr do sol nas Salinas Grandes: transfer e entrada",
            "As Salinas Grandes ao pôr do sol, com passeio guiado no salar, entrada e lanche gourmet. Transfer ida e volta desde San Salvador de Jujuy."
        },
        ["yungas-express"] = new[]
        {
            "Yungas Express, 2 days: transfer, lodging and entries",
            "Two days in the Jujuy Yungas: transfer, one night in San Francisco, breakfast and dinner, entrances and a local guide. The short version, all arranged.",
            "Yungas Express, 2 jours : transfert et hébergement",
            "Deux jours dans les Yungas de Jujuy : transfert, une nuit à San Francisco, petit-déjeuner et dîner, entrées et guide local. La version courte.",
            "Yungas Express, 2 dias: transfer, hospedagem e entradas",
            "Dois dias nas Yungas de Jujuy: transfer, uma noite em San Francisco, café da manhã e jantar, entradas e guia local. A versão curta, tudo resolvido."
        },
        ["tilcara-calilegua"] = new[]
        {
            "Tilcara to Calilegua trek, 5 days: 65 km with refuges",
            "Five days on foot from Tilcara to Calilegua, 65 km. Four nights between Tilcara and mountain refuges, all meals, muleteers, mules and the return trip.",
            "Trek Tilcara-Calilegua, 5 jours : 65 km et refuges",
            "Cinq jours à pied de Tilcara à Calilegua, 65 km. Quatre nuits entre Tilcara et les refuges, tous les repas, muletiers, mules et le retour.",
            "Travessia Tilcara-Calilegua, 5 dias: 65 km a pé",
            "Cinco dias a pé de Tilcara a Calilegua, 65 km. Quatro noites entre Tilcara e refúgios, todas as refeições, tropeiros, mulas e o retorno."
        },
        ["iruya-nazareno"] = new[]
        {
            "Iruya and Nazareno, 5 days: transfers, lodging, meals",
            "Five days through Iruya and Nazareno, in Salta: bus from Humahuaca, internal transfers, four nights of accommodation and all meals.",
            "Iruya et Nazareno, 5 jours : transferts et repas",
            "Cinq jours entre Iruya et Nazareno, à Salta : bus depuis Humahuaca, transferts internes, quatre nuits d'hébergement et tous les repas.",
            "Iruya e Nazareno, 5 dias: transfers e refeições",
            "Cinco dias por Iruya e Nazareno, em Salta: ônibus desde Humahuaca, transfers internos, quatro noites de hospedagem e todas as refeições."
        },
        ["conociendo-las-yungas"] = new[]
        {
            "Jujuy Yungas, 3 days: transfer, lodging and entries",
            "Three days in the Jujuy Yungas: transfer, two nights of lodging in San Francisco, breakfasts and dinners, entrances and a local guide. All arranged.",
            "Yungas de Jujuy, 3 jours : transfert et hébergement",
            "Trois jours dans les Yungas de Jujuy : transfert, deux nuits à San Francisco, petits-déjeuners et dîners, entrées et guide local. Tout est organisé.",
            "Yungas de Jujuy, 3 dias: transfer e hospedagem",
            "Três dias nas Yungas de Jujuy: transfer, duas noites de hospedagem em San Francisco, cafés da manhã e jantares, entradas e guia local."
        },
        ["recorriendo-la-quebrada"] = new[]
        {
            "Quebrada de Humahuaca and Hornocal: transfer and entry",
            "The Quebrada de Humahuaca and the Hornocal in a day, with entrance to the Hornocal and to the Quebrada de Las Señoritas. Transfer from San Salvador.",
            "Quebrada de Humahuaca et Hornocal : transfert inclus",
            "La Quebrada de Humahuaca et le Cerro Hornocal en une journée, avec les entrées au Hornocal et à la Quebrada de Las Señoritas. Transfert inclus.",
            "Quebrada de Humahuaca e Hornocal: transfer e entradas",
            "A Quebrada de Humahuaca e o Cerro Hornocal em um dia, com entradas ao Hornocal e à Quebrada de Las Señoritas. Transfer desde San Salvador."
        },
        ["especial-the-canuto-glamping"] = new[]
        {
            "The Canuto Glamping, Jujuy: 3 days with transfer",
            "Three days and two nights at The Canuto Glamping. Return transfer from San Salvador, internal transfers, two breakfasts, two dinners and one lunch.",
            "The Canuto Glamping, Jujuy : 3 jours avec transfert",
            "Trois jours et deux nuits au Canuto Glamping. Transfert aller-retour depuis San Salvador, transferts internes, deux petits-déjeuners et deux dîners.",
            "The Canuto Glamping, Jujuy: 3 dias com transfer",
            "Três dias e duas noites no The Canuto Glamping. Transfer ida e volta de San Salvador, transfers internos, dois cafés da manhã e dois jantares."
        },
        ["especial-la-sala"] = new[]
        {
            "La Sala de Lozano: 3 days in a 1775 house, Jujuy",
            "Three days with a house at the centre: La Sala de Yolanda, a staging post on the Camino Real since 1775. Yala, Termas de Reyes and the salt flats.",
            "La Sala de Lozano : 3 jours dans une maison de 1775",
            "Trois jours avec une maison pour centre : La Sala de Yolanda, relais du Camino Real depuis 1775. Yala, les thermes de Reyes et les salines.",
            "La Sala de Lozano: 3 dias em um casarão de 1775",
            "Três dias com uma casa como centro: La Sala de Yolanda, posta do Camino Real desde 1775. Yala, as Termas de Reyes e as salinas."
        },
        ["especial-ecolodge-de-la-selva"] = new[]
        {
            "Ecolodge de la Selva, Jujuy: 3 days with meals",
            "Three days and two nights at the Ecolodge de la Selva. Transfer, two breakfasts, two dinners, lunch at Canuto Glamping and entrance to Termas de Reyes.",
            "Ecolodge de la Selva, Jujuy : 3 jours, repas inclus",
            "Trois jours et deux nuits à l'Ecolodge de la Selva. Transfert, deux petits-déjeuners, deux dîners, déjeuner au Canuto Glamping et entrée aux thermes.",
            "Ecolodge de la Selva, Jujuy: 3 dias com refeições",
            "Três dias e duas noites no Ecolodge de la Selva. Transfer, dois cafés da manhã, dois jantares, almoço no Canuto Glamping e entrada nas Termas de Reyes."
        },
        ["especial-finca-la-fe"] = new[]
        {
            "Finca la Fé, Jujuy: 4 days in a lodge, with dinners",
            "Four days with nights in San Francisco and at the Finca la Fé lodge. Three-course French dinners, continental breakfasts and a gourmet picnic.",
            "Finca la Fé, Jujuy : 4 jours en lodge, dîners inclus",
            "Quatre jours avec des nuits à San Francisco et au lodge Finca la Fé. Dîners français en trois services, petits-déjeuners continentaux et pique-nique.",
            "Finca la Fé, Jujuy: 4 dias em lodge, com jantares",
            "Quatro dias com noites em San Francisco e no lodge Finca la Fé. Jantares franceses de três tempos, cafés da manhã continentais e piquenique gourmet."
        }
    };
    foreach (var par in seoPorIdioma)
    {
        var exSeo = db.ExcursionesWeb.FirstOrDefault(x => x.Clave == par.Key);
        if (exSeo == null) continue;
        if (string.IsNullOrWhiteSpace(exSeo.TituloSeoEn)) exSeo.TituloSeoEn = par.Value[0];
        if (string.IsNullOrWhiteSpace(exSeo.ResumenEn))   exSeo.ResumenEn   = par.Value[1];
        if (string.IsNullOrWhiteSpace(exSeo.TituloSeoFr)) exSeo.TituloSeoFr = par.Value[2];
        if (string.IsNullOrWhiteSpace(exSeo.ResumenFr))   exSeo.ResumenFr   = par.Value[3];
        if (string.IsNullOrWhiteSpace(exSeo.TituloSeoPt)) exSeo.TituloSeoPt = par.Value[4];
        if (string.IsNullOrWhiteSpace(exSeo.ResumenPt))   exSeo.ResumenPt   = par.Value[5];
    }
    db.SaveChanges();
    // ---- El orden de la lista, de una vez ----
    //
    // Primer intento: se repartieron entre las cuatro Selecta los lugares que ya
    // ocupaban. No alcanzó, y el motivo vale anotarlo: varias experiencias comparten
    // el MISMO número de orden, así que entre ellas el lugar lo decide la base y puede
    // cambiar de un arranque a otro. Con empates, reordenar es imposible.
    //
    // Así que se numera la lista entera de diez en diez, respetando el orden que ya se
    // veía, y se mete la línea Selecta en el orden que pidió Lautaro: Canuto, La Sala,
    // EcoLodge y Finca la Fé, que cierra por ser la más difícil de conseguir.
    //
    // Corre una sola vez: después quedan todos en múltiplos de diez y la condición ya
    // no se cumple. Desde el panel se sigue editando como siempre.
    if (db.ExcursionesWeb.Any(x => x.Activa && x.Orden % 10 != 0))
    {
        var lista = db.ExcursionesWeb.Where(x => x.Activa)
                      .OrderBy(x => x.Orden).ThenBy(x => x.Id).ToList();
        var ordenSelecta = new[] { "especial-the-canuto-glamping", "especial-la-sala",
                                   "especial-ecolodge-de-la-selva", "especial-finca-la-fe" };
        // Sólo se reordena la línea si están exactamente esas cuatro: si mañana se suma
        // o se da de baja una Selecta, se renumera igual pero sin tocar su orden.
        var puedeOrdenar = lista.Where(x => x.EsSelecta).Select(x => x.Clave).OrderBy(x => x)
                               .SequenceEqual(ordenSelecta.OrderBy(x => x));
        var cola = new Queue<string>(ordenSelecta);
        var final = new List<Wamani.Reservas.Models.ExcursionWeb>();
        foreach (var ex in lista)
        {
            if (puedeOrdenar && ex.EsSelecta && cola.Count > 0)
            {
                // Ojo: el Dequeue va ANTES y en su propia variable. Adentro del
                // lambda se ejecutaba una vez por cada fila que First iba mirando,
                // y vaciaba la cola a la primera vuelta.
                var claveSel = cola.Dequeue();
                final.Add(lista.First(x => x.Clave == claveSel));
            }
            else
                final.Add(ex);
        }
        for (var i = 0; i < final.Count; i++) final[i].Orden = (i + 1) * 10;
        db.SaveChanges();
    }

    // ---- Los testimonios de ejemplo pasan a ser reseñas REALES de Google ----
    //
    // Cuando se armó la web quedaron tres testimonios inventados, firmados "María —
    // ejemplo", "Juan — ejemplo" y "Lucía — ejemplo". Se reemplazan por tres reseñas de
    // verdad, copiadas tal cual de la ficha de Google (las más recientes).
    //
    // Sólo se tocan los que tienen "ejemplo" en el nombre: si desde el panel se cargan
    // otros, o se editan éstos, no se vuelven a pisar nunca.
    var testimoniosDeEjemplo = db.TestimoniosWeb.Where(t => t.Nombre.Contains("ejemplo")).ToList();
    if (testimoniosDeEjemplo.Count > 0)
    {
        db.TestimoniosWeb.RemoveRange(testimoniosDeEjemplo);
        db.TestimoniosWeb.AddRange(
            new Wamani.Reservas.Models.TestimonioWeb
            {
                Texto = "Muy buena la travesía de dos días a las yungas!!! Facu, nuestro guía, un crack. " +
                        "No solo nos coordinó todo el viaje, sino que nos hizo probar la sopa de maní (un manjar) " +
                        "y alfajores de tomate! La cabaña de San Francisco muy buena y la cena Gourmet también. " +
                        "Con gusto a poco de lo bien que la pasamos!!",
                Nombre = "Marcos Garro",
                Lugar = "Travesía a las Yungas",
                Orden = 1,
                Activo = true
            },
            new Wamani.Reservas.Models.TestimonioWeb
            {
                Texto = "Hermosa travesía realizada por Quebrada - Yungas Jujeñas con Wamani Turismo... " +
                        "conociendo lugares únicos y mágicos y personas maravillosas, disfrutando de la vida " +
                        "y de la naturaleza!! Muchas gracias por todo a nuestro guía Facu (genio!!!), que hizo " +
                        "que conociéramos cada rinconcito y que este viaje sea inolvidable.",
                Nombre = "Claudia Marcela Abatte",
                Lugar = "Quebrada y Yungas jujeñas",
                Orden = 2,
                Activo = true
            },
            new Wamani.Reservas.Models.TestimonioWeb
            {
                Texto = "Increíble experiencia! Hice 3 días en las yungas y fue hermoso todo. Muy amigable " +
                        "para gente que le gusta aventurarse pero con buenos lugares para descansar y comer rico!!! " +
                        "Volveré a verlos para Tilcara-Calilegua que me queda pendiente 💚🌱",
                Nombre = "Guadalupe Mallo",
                Lugar = "3 días en las Yungas",
                Orden = 3,
                Activo = true
            });
        db.SaveChanges();
    }

    // Corrección (una sola vez): SOLO Tilcara-Calilegua, Humahuaca-Yungas e
    // Iruya-Nazareno son travesías. Las demás son excursiones (aunque duren
    // varios días). Como el guard es EsTravesia==true, una vez corregidas no se
    // vuelven a tocar; si los chicos después cambian algo desde el panel, queda.
    var claves = new[] { "yungas", "yungas-express", "ecolodge" };
    foreach (var e in db.ExcursionesWeb.Where(x => x.EsTravesia && claves.Contains(x.Clave)))
    {
        e.EsTravesia = false;
        e.Chip = e.Chip.Replace("Travesía · ", "").Replace("Travesía", "").Trim();
    }
    db.SaveChanges();

    // El video de la bandera no combinaba (tamaño distinto) → se saca. Una sola vez.
    var banderas = db.VideosWeb.Where(v => v.Archivo == "video-bandera.mp4").ToList();
    if (banderas.Count > 0) { db.VideosWeb.RemoveRange(banderas); db.SaveChanges(); }

    // Normaliza las "claves" viejas y cortas a las definitivas (que usan los puntos
    // del mapa), por si alguna base quedó con las cortas. Idempotente: una vez
    // cambiadas, la clave corta ya no existe y no vuelve a tocar nada.
    var clavesMapa = new Dictionary<string, string>
    {
        ["salinas"] = "atardecer-en-las-salinas",
        ["quebrada"] = "recorriendo-la-quebrada",
        ["jordan"] = "termas-de-jordan",
        ["lagunas"] = "ruta-de-lagunas-y-termas",
        ["santuyoc"] = "cascada-santuyoc-y-angosto-de-jaire",
        ["yungas"] = "conociendo-las-yungas",
        ["tilcara"] = "tilcara-calilegua",
        ["iruya"] = "iruya-nazareno",
        ["ecolodge"] = "especial-ecolodge-de-la-selva",
    };
    var huboCambioClave = false;
    foreach (var e in db.ExcursionesWeb.ToList())
        if (clavesMapa.TryGetValue(e.Clave, out var definitiva)) { e.Clave = definitiva; huboCambioClave = true; }
    if (huboCambioClave) db.SaveChanges();
}

// Configuración del sitio

// En internet estamos detrás del "portero" de Render (que maneja el candado https).
// Esto le dice a la app que confíe en ese portero para saber que la visita vino por https.
var reenvio = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
reenvio.KnownNetworks.Clear();
reenvio.KnownProxies.Clear();
app.UseForwardedHeaders(reenvio);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// /web/ es la dirección VIEJA de la landing: ahora vive en la raíz. Se manda con 301
// (permanente) para que Google traslade a "/" lo que tenía acumulado en /web/ y para que
// el que la tenga en favoritos no se quede en una copia. Va ANTES de los archivos
// estáticos, que si no entregarían el index.html sin llegar hasta acá.
//
// Sólo la dirección exacta: /web/img/…, /web/contenido.js y /web/consulta siguen
// funcionando igual, y de hecho la página los necesita.
app.Use(async (ctx, siguiente) =>
{
    var ruta = ctx.Request.Path.Value ?? "";
    if (ruta.Equals("/web", StringComparison.OrdinalIgnoreCase) ||
        ruta.Equals("/web/", StringComparison.OrdinalIgnoreCase) ||
        ruta.Equals("/web/index.html", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.Redirect("/" + ctx.Request.QueryString, permanent: true);
        return;
    }
    await siguiente();
});

// Hace que una carpeta (ej. /web/) muestre su index.html automáticamente.
// Solo afecta a carpetas que TIENEN index.html; la raíz "/" sigue siendo el
// sistema (no hay index.html en wwwroot), así que no cambia nada del sistema.
app.UseResponseCompression();

app.UseDefaultFiles();

// Servir archivos estáticos, agregando el tipo del manifiesto de la app (PWA)
var tiposArchivo = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
tiposArchivo.Mappings[".webmanifest"] = "application/manifest+json";
// ═══════════════════════════════════════════════════════════════════════
//  Cuánto tiempo guarda el navegador cada archivo (Cache-Control)
//
//  Medido el 13/11/2026 con PageSpeed: la home pesa 15 MB y NINGÚN archivo traía
//  este encabezado ("TTL en caché: None" sobre 14.976 KiB). Sin él, el que vuelve a
//  entrar a la web se baja todo de nuevo, como si fuera la primera visita. Encima el
//  sitio está detrás de Cloudflare, que sin este encabezado contesta
//  "cf-cache-status: DYNAMIC": tampoco lo guarda en el borde.
//
//  La regla es simple y depende de si el nombre del archivo puede cambiar de contenido:
//
//   • Las fotos que suben los chicos se llaman "sube-<hash>.webp": ese nombre es único
//     y su contenido NO cambia nunca (al editar una excursión se guarda un archivo
//     nuevo con otro nombre). Por eso van un año y con "immutable", que le dice al
//     navegador que ni siquiera pregunte.
//   • Las fotos, el CSS y los videos que vienen con la app tienen nombre fijo
//     (hero-quebrada.webp) y SÍ pueden cambiar en un deploy: van un día. Alcanza para
//     que el visitante no los baje dos veces en la misma visita, y al día siguiente
//     ya ve lo nuevo.
//   • Las páginas (.html) y los .js siguen como estaban, con "no-cache": se revisan
//     siempre contra el servidor. Es lo que hace que una traducción corregida o un
//     texto nuevo se vean al instante. No se toca.
// ═══════════════════════════════════════════════════════════════════════
static void PonerCache(Microsoft.AspNetCore.StaticFiles.StaticFileResponseContext ctx)
{
    var n = ctx.File.Name;

    if (n.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
        n.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Context.Response.Headers["Cache-Control"] = "no-cache, must-revalidate";
        return;
    }

    // Las tipografias de la marca viven en /fonts/ y no cambian nunca: si alguna
    // vez hay que cambiar una, SE LE CAMBIA EL NOMBRE AL ARCHIVO, porque con este
    // encabezado el navegador que ya la tiene no vuelve a preguntar por ella en
    // un ano. Mismo trato que las fotos subidas desde el panel.
    var esFuente = n.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase) ||
                   n.EndsWith(".woff",  StringComparison.OrdinalIgnoreCase);

    var esSubida = n.StartsWith("sube-", StringComparison.OrdinalIgnoreCase);
    ctx.Context.Response.Headers["Cache-Control"] = (esSubida || esFuente)
        ? "public, max-age=31536000, immutable"
        : "public, max-age=86400";
}

app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = tiposArchivo,

    // Las PÁGINAS (.html) se revisan siempre contra el servidor antes de mostrarse.
    //
    // Sin esto el navegador se queda con la copia que bajó la primera vez y no se entera
    // de los cambios: se subía algo a la web y el que ya la había visitado seguía viendo
    // la versión vieja. "no-cache" no significa "no la guardes", sino "preguntá si cambió
    // antes de usarla": si no cambió, el servidor contesta que siga con la que tiene.
    //
    // Las fotos, el CSS y el logo se siguen guardando normalmente (son los que pesan).
    //
    // Los .js van igual que el .html, y por la misma razón. Detectado el 02/09/2026:
    // se subió una traducción nueva, el servidor ya la tenía, pero el navegador seguía
    // usando el idiomas-textos.js que había bajado antes. Cualquier corrección de una
    // traducción habría quedado invisible para el que ya visitó la web. Pesan poco y
    // con "no-cache" el servidor contesta "no cambió" sin mandarlos de nuevo.
    OnPrepareResponse = PonerCache
});

// Si hay disco persistente (internet), servir los comprobantes guardados ahí
// en la misma dirección /comprobantes de siempre (así los links no cambian).
var carpetaComprobantes = Environment.GetEnvironmentVariable("UPLOADS_DIR");
if (!string.IsNullOrWhiteSpace(carpetaComprobantes))
{
    Directory.CreateDirectory(carpetaComprobantes);

    // CANDADO: los archivos que adjunta la gente en el formulario de la web se guardan en
    // UPLOADS_DIR/consultas, que queda ADENTRO de la carpeta que se publica acá abajo como
    // /comprobantes. Sin esto, cualquiera podría bajarlos con la dirección
    // /comprobantes/consultas/7.pdf, sin iniciar sesión.
    // Esos archivos se bajan SÓLO desde el panel, por la pantalla de Consultas.
    app.Use(async (ctx, siguiente) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/comprobantes/consultas"))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await siguiente();
    });

    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(carpetaComprobantes),
        RequestPath = "/comprobantes"
    });

    // Fotos que suben los chicos para la web pública (persisten en el disco).
    // Se sirven en /web/img; las que vienen con la app siguen en wwwroot/web/img.
    // Debe ser la MISMA carpeta que usa Services/FotosWeb.Carpeta().
    var carpetaFotosWeb = Path.GetFullPath(Path.Combine(carpetaComprobantes, "webfotos"));
    Directory.CreateDirectory(carpetaFotosWeb);
    // OJO: éste es el que de verdad sirve las fotos de la web en internet. Las
    // "sube-<hash>.webp" viven acá, en el disco persistente, NO en wwwroot. Sin
    // PonerCache acá, el encabezado de más arriba no las alcanza y se siguen bajando
    // enteras en cada visita (era el caso hasta el 13/11/2026).
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(carpetaFotosWeb),
        RequestPath = "/web/img",
        OnPrepareResponse = PonerCache
    });
}

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// ═══════════════════════════════════════════════════════════════════════
//  CANDADO para los usuarios con acceso limitado a UNA excursión
//
//  Pensado para un colaborador de afuera (por ejemplo, un socio sólo de una
//  travesía): tiene que poder cargar los costos, ver la rentabilidad, manejar el
//  operativo y anotar los pasajeros que consigue de ESA excursión, y NADA MÁS.
//  No tiene que ver la plata de Wamani ni los precios de las otras excursiones.
//
//  El criterio es al revés del habitual: acá está TODO PROHIBIDO y se habilita
//  sólo lo que figura en esta lista. Si mañana se agrega una pantalla nueva al
//  sistema, ese usuario NO la va a ver hasta que alguien la agregue acá a mano.
//  Es a propósito: preferimos que le falte una pantalla y no que se le escape la
//  plata de la empresa.
//
//  Además de la pantalla, se controla el NÚMERO de excursión que viene en la
//  dirección: aunque escriba a mano el id de otra travesía, no entra.
// ═══════════════════════════════════════════════════════════════════════
app.Use(async (ctx, siguiente) =>
{
    // Los permisos se leen de la BASE en cada pedido, NO de la sesión.
    //
    // Es a propósito: la sesión dura 14 días, así que si se guardaran ahí, cambiarle los
    // permisos a alguien —o darlo de baja— no tendría efecto hasta que volviera a entrar.
    // Con esto, un cambio en Usuarios se aplica en el próximo clic.
    List<int> permitidas;
    var soloTravesias = false;
    if (ctx.User?.Identity?.IsAuthenticated != true)
    {
        await siguiente();
        return;
    }
    else
    {
        var idTxt = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var baseDatos = ctx.RequestServices.GetRequiredService<AppDbContext>();
        var quien = int.TryParse(idTxt, out var uid)
            ? await baseDatos.Usuarios.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid)
            : null;

        // Usuario borrado o desactivado mientras tenía la sesión abierta: se lo saca.
        if (quien is null || !quien.Activo)
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            ctx.Response.Redirect("/Login");
            return;
        }

        permitidas = quien.IdsPermitidos();
        soloTravesias = quien.SoloTravesias;
    }

    // EL USUARIO DE CANUTO: ve las travesias compartidas y NADA mas.
    // Todo prohibido salvo /Travesias y lo que hace falta para entrar y salir.
    if (soloTravesias)
    {
        var r = (ctx.Request.Path.Value ?? "/").TrimEnd('/');
        if (r.Length == 0) r = "/";
        var libre = Path.HasExtension(r)
                 || r.Equals("/", StringComparison.Ordinal)
                 || r.StartsWith("/Travesias", StringComparison.OrdinalIgnoreCase)
                 || r.Equals("/Login", StringComparison.OrdinalIgnoreCase)
                 || r.Equals("/Logout", StringComparison.OrdinalIgnoreCase)
                 || r.Equals("/Error", StringComparison.OrdinalIgnoreCase);
        if (!libre) { ctx.Response.Redirect("/Travesias"); return; }
        await siguiente();
        return;
    }

    if (permitidas.Count == 0)
    {
        await siguiente();          // socio de Wamani: ve todo, como siempre
        return;
    }

    var ruta = (ctx.Request.Path.Value ?? "/").TrimEnd('/');
    if (ruta.Length == 0) ruta = "/";

    // Archivos (css, imágenes, comprobantes): no son pantallas, pasan derecho
    if (Path.HasExtension(ruta)) { await siguiente(); return; }

    // Entrar y salir siempre tienen que funcionar. "/" también: desde el 15/09/2026 es
    // la web pública, que la ve cualquiera —no tiene sentido negársela justo a alguien
    // que además trabaja con nosotros.
    if (ruta.Equals("/", StringComparison.Ordinal) ||
        ruta.Equals("/Login", StringComparison.OrdinalIgnoreCase) ||
        ruta.Equals("/Logout", StringComparison.OrdinalIgnoreCase) ||
        ruta.Equals("/Error", StringComparison.OrdinalIgnoreCase))
    { await siguiente(); return; }

    // Las pantallas habilitadas, y con qué nombre viaja el número de excursión
    // en cada una (null = esa pantalla no lleva número).
    var habilitadas = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
    {
        ["/Operativo"]              = null,          // la lista, ya filtrada a lo suyo
        ["/Operativo/Index"]        = null,
        ["/Operativo/Salida"]       = "excursionId",
        ["/Operativo/Pagar"]        = "excursionId", // detalle de lo que falta pagar
        ["/Operativo/Reservas"]     = "excursionId", // toda la gente anotada en su travesía
        ["/Excursiones"]            = null,          // la lista, filtrada: de ahí entra a los costos
        ["/Excursiones/Index"]      = null,
        ["/Excursiones/Cargar"]     = "id",          // los costos de una travesía suya
        ["/Rentabilidad"]           = null,          // la lista, filtrada
        ["/Rentabilidad/Index"]     = null,
        ["/Rentabilidad/Detalle"]   = "id",
        ["/Rentabilidad/Comparar"]  = "excursionId",
        ["/Reservas/Cargar"]        = null,          // anotar los pasajeros que consigue
    };

    if (!habilitadas.TryGetValue(ruta, out var campoId))
    {
        // Pantalla no habilitada: se lo manda a la suya, sin explicaciones
        ctx.Response.Redirect("/Operativo");
        return;
    }

    // Si la pantalla lleva número de excursión, tiene que ser el suyo
    if (campoId is not null)
    {
        var valor = ctx.Request.Query[campoId].ToString();
        if (!int.TryParse(valor, out var pedida) || !permitidas.Contains(pedida))
        {
            ctx.Response.Redirect("/Operativo");
            return;
        }
    }

    await siguiente();
});

app.MapRazorPages();

// La "puerta de entrada" (la dirección raíz) muestra la LANDING pública.
// Así, cuando se conecte el dominio (wamaniturismo.com), los visitantes ven la
// web y NO el sistema. Los chicos entran al sistema por /panel (requiere login).
// Se conserva lo que venga después del "?" (hoy: ?lang=en / ?lang=fr / ?lang=pt). Sin esto, el
// enlace en inglés que le damos a Google terminaba en la web en castellano.
// Desde el 15/09/2026 la landing se SIRVE acá, ya no redirige a /web/. El motivo es de
// buscadores: wamaniturismo.com es la dirección que repartimos (tarjetas, folletos,
// Instagram) y la que declaran el sitemap y los hreflang, pero respondía con una
// redirección temporal. Para Google eso significa "no consolides nada acá", así que la
// autoridad quedaba repartida entre dos direcciones y el informe de Indexación marcaba
// páginas duplicadas. Ahora / responde 200 y /web/ manda 301 hacia acá (más abajo).
//
// El archivo sigue viviendo en wwwroot/web/: sólo cambia por dónde se entrega. Por eso
// index.html tuvo que pasar sus rutas a absolutas (/web/img/…, /web/idiomas.js): siendo
// relativas, servido desde la raíz las hubiera buscado en /img/ y no cargaba nada.
app.MapGet("/", (HttpContext ctx, IWebHostEnvironment entorno) =>
{
    // Igual que el resto de las páginas: se revisa contra el servidor antes de usarse,
    // para que nadie siga viendo una versión vieja después de publicar un cambio.
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(entorno.WebRootPath, "web", "index.html"),
                        "text/html; charset=utf-8");
}).AllowAnonymous();

// La página del QR de la feria (FIT). Sin la barra final el servidor no encuentra la
// carpeta, así que se la agregamos: wamaniturismo.com/receptivo funciona igual.
app.MapGet("/receptivo", () => Results.Redirect("/receptivo/")).AllowAnonymous();

// Dirección corta para el QR de los días profesionales de la feria: entra directo a la
// parte de agencias, sin la pregunta de "¿sos viajero o agencia?". En esos días todo el
// que escanea es del rubro y ese paso de más sólo estorba.
// OJO: se registra UNA sola vez, sin la barra final. Poner las dos versiones hace que el
// servidor no sepa cuál usar y devuelva error 500 (ya pasó, ver el historial).
app.MapGet("/agencias", () => Results.Redirect("/receptivo/#agencia")).AllowAnonymous();

// ═══════════════════════════════════════════════════════════════════════
//  Las direcciones de la WEB ANTERIOR (la de Webnode)
//
//  Aquella web tenía una página por excursión (wamaniturismo.com/conociendo-las-yungas).
//  Ese sitio ya no existe: el dominio ahora apunta acá, así que esas direcciones daban
//  "página no encontrada" — y Google todavía las muestra en los resultados, así que la
//  gente que hacía clic se llevaba un error.
//
//  Con esto, cada una lleva a la página propia de ESA excursión. El redirect es
//  "permanente" (301), que es la forma de decirle a Google "esto se mudó acá": con el
//  tiempo reemplaza la dirección vieja por la nueva y le pasa lo que tenía ganado.
//
//  31/10/2026 — antes apuntaban a "/web/#excursion" y eso tenía dos problemas, los dos
//  visibles en Search Console: (1) /web/ ya manda 301 a "/", así que Google tenía que dar
//  DOS saltos, y en una cadena así buena parte de la fuerza se pierde por el camino
//  (de hecho /web/ seguía apareciendo en el buscador con 53 impresiones y ningún clic);
//  (2) peor todavía, el "#excursion" nunca le llega al servidor, así que el que buscaba
//  "termas de jordan" aterrizaba en la portada y tenía que buscar la excursión a mano.
//  Como desde entonces cada excursión tiene su propia página (/excursiones/...), ahora
//  cada dirección vieja va DERECHO a la página de esa excursión, de un solo salto.
//
//  Se listan una por una a propósito, en vez de atrapar cualquier dirección: así no se
//  toca ninguna ruta del sistema y lo que no está en la lista sigue dando 404.
// ═══════════════════════════════════════════════════════════════════════
var paginasWebAnterior = new[]
{
    "conociendo-las-yungas", "yungas-express", "tilcara-calilegua", "iruya-nazareno",
    "humahuaca-yungas", "termas-de-jordan", "recorriendo-la-quebrada",
    "ruta-de-lagunas-y-termas", "atardecer-en-las-salinas",
    "cascada-santuyoc-y-angosto-de-jaire", "especial-ecolodge-de-la-selva",
};

foreach (var pagina in paginasWebAnterior)
{
    var destino = "/excursiones/" + pagina;
    // Una sola por página: para el servidor, "/pagina" y "/pagina/" son la misma dirección,
    // así que registrar las dos formas hacía que no supiera cuál usar y tiraba error.
    app.MapGet("/" + pagina, () => Results.Redirect(destino, permanent: true)).AllowAnonymous();
}

// La nota de la Quebrada vivió un rato en una dirección más larga. Google todavía la
// tiene indexada y daba 404. Mismo criterio que arriba: 301 a la dirección buena, para
// que el que llega desde el buscador caiga en la nota y no en un error.
app.MapGet("/blog/quebrada-de-humahuaca-jujuy",
    () => Results.Redirect("/blog/quebrada-de-humahuaca/", permanent: true)).AllowAnonymous();

// La política de privacidad es una página estática (wwwroot/privacidad/index.html) y vive
// en "/privacidad/", con la barra final. Sin esto, "/privacidad" a secas daba 404: los
// archivos estáticos sólo contestan la dirección con barra. Importa porque ESA es la
// dirección que se carga en los formularios de clientes potenciales de Meta, y la escribe
// una persona a mano.
// "/privacy" existía de antes: era la página de ejemplo que trae la plantilla de ASP.NET y,
// como el sistema pide login, al que entraba le aparecía la pantalla de "Entrar" — peor que
// un error. Se borró esa página y la dirección ahora lleva acá.
app.MapGet("/privacidad", () => Results.Redirect("/privacidad/", permanent: true)).AllowAnonymous();
app.MapGet("/privacy", () => Results.Redirect("/privacidad/", permanent: true)).AllowAnonymous();

// ═══════════════════════════════════════════════════════════════════════
//  "Puente" que le pasa a la LANDING (web pública) su contenido editable:
//  teléfono, redes, textos, excursiones, testimonios y equipo.
//  Se sirve como un archivo JavaScript (define window.CONTENIDO) y es
//  PÚBLICO (sin login), porque lo tiene que leer cualquier visitante.
// ═══════════════════════════════════════════════════════════════════════
app.MapGet("/web/contenido.js", (AppDbContext db) =>
{
    string[] Lineas(string s) => (s ?? "").Replace("\r", "")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    var c = db.ContenidoWeb.FirstOrDefault() ?? new Wamani.Reservas.Models.ContenidoWeb();
    var exc = db.ExcursionesWeb.Where(e => e.Activa).OrderBy(e => e.Orden).ToList()
        .Select(e => new
        {
            clave = e.Clave, n = NombreWeb(e.Clave, e.Nombre), chip = e.Chip, t = e.EsTravesia, sel = e.EsSelecta, c = e.Color, img = FotoTarjetaWeb(e.Clave, e.Foto),
            // galería: la foto principal primero y después las adicionales (sin repetir)
            fotos = new[] { e.Foto }.Concat(Lineas(e.Fotos)).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToArray(),
            resumen = ResumenWeb(e.Clave, e.Resumen), epoca = CambiaPorEpoca(e.Clave), datos = Lineas(e.Datos), itinerario = Lineas(e.Itinerario),
            incluye = Lineas(e.Incluye), llevar = e.Llevar
        });
    var test = db.TestimoniosWeb.Where(t => t.Activo).OrderBy(t => t.Orden).ToList()
        .Select(t => new { texto = t.Texto, nombre = t.Nombre, lugar = t.Lugar });
    var eq = db.IntegrantesWeb.OrderBy(i => i.Orden).ToList()
        .Select(i => new { nombre = i.Nombre, rol = i.Rol, bio = i.Bio, foto = i.Foto });
    var vids = db.VideosWeb.Where(v => v.Activo).OrderBy(v => v.Orden).ToList()
        .Select(v => new { titulo = v.Titulo, desc = v.Descripcion, archivo = v.Archivo, poster = v.Poster, vertical = v.Vertical });

    var datos = new
    {
        whatsapp = c.Whatsapp, instagram = c.Instagram, facebook = c.Facebook, linktree = c.Linktree,
        email = c.Email, ubicacion = c.Ubicacion, heroTexto = c.HeroTexto,
        googlePuntaje = c.GooglePuntaje, googleOpiniones = c.GoogleOpiniones,
        quienes = new[] { c.Quienes1, c.Quienes2, c.Quienes3 },
        excursiones = exc, testimonios = test, equipo = eq, videos = vids
    };
    var json = System.Text.Json.JsonSerializer.Serialize(datos,
        new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    return Results.Content("window.CONTENIDO = " + json + ";", "application/javascript; charset=utf-8");
}).AllowAnonymous();

// ═══════════════════════════════════════════════════════════════════════
//  UNA PÁGINA PROPIA POR EXCURSIÓN  (/excursiones/hornocal, /excursiones/salinas…)
//
//  Por qué existe: la web pública es UNA sola dirección (/web/) y las experiencias
//  se abren en una ventanita adentro. Google ve entonces una única página y no puede
//  mandar a nadie "a la mitad" de ella: en Search Console se comprobó que el 100 % de
//  las visitas de buscador son de gente que escribió "wamani" — de búsquedas como
//  "excursión al Hornocal" no llega nadie, porque no hay ninguna página que hable
//  de eso.
//
//  Estas páginas se arman en el servidor con el MISMO contenido que ya carga Lautaro
//  desde el panel (tabla ExcursionesWeb): no hay que escribir nada dos veces. Cada una
//  tiene su título, su descripción y su itinerario como texto de verdad, que es lo
//  único que Google sabe leer.
//
//  NO reemplazan a la web: son la puerta de entrada desde el buscador. El visitante
//  lee, y de ahí va a WhatsApp o a la web completa.
// ═══════════════════════════════════════════════════════════════════════
// En la web publica la excursion de un dia se muestra como "Las Yungas" y no
// como "Termas de Jordan": de diciembre a mayo las termas cierran y el
// recorrido pasa a la Fuente del Jaguar, el Refugio del Tapir y el Cañon de
// los Loros, asi que la ficha no puede llamarse como una sola parada.
// OJO: esto es SOLO el rotulo de la web. En el sistema de reservas, en el
// operativo y en la base la excursion sigue llamandose igual, para no tocar
// las salidas ya cargadas.
static string NombreWeb(string clave, string nombre)
    => clave == "termas-de-jordan" ? "Las Yungas" : nombre;

// Mismo motivo: el resumen que carga Lautaro en el panel nombra las termas, y
// de diciembre a mayo no se visitan. En la web la de un dia se presenta por la
// region. Es SOLO el texto de la tarjeta y de la ficha: en el panel y en el
// sistema el resumen sigue siendo el que el escribio.
// Este es el unico lugar donde vive ese texto: lo usan la tarjeta del mapa y
// la ficha. Si hay que cambiarlo, se cambia aca y listo.
static string ResumenWeb(string clave, string resumen)
    => clave == "termas-de-jordan"
        ? "Día completo en las Yungas, la selva de montaña de Jujuy. Traslado ida y vuelta, entrada, guía local y seguro. Grupos chicos y todo resuelto."
        : resumen;

// Las tres de las Yungas cambian de recorrido segun el mes. La tarjeta del mapa
// lo avisa para que nadie llegue a la ficha esperando algo que esa fecha no se
// hace. Si manana le pasa lo mismo a otra excursion, se agrega aca.
static bool CambiaPorEpoca(string clave)
    => clave is "termas-de-jordan" or "yungas-express" or "conociendo-las-yungas";

// Mismo motivo que el nombre y el resumen: la tapa de la ficha de un dia no
// puede ser la pileta de las Termas de Jordan, porque de diciembre a mayo no se
// visita. Va una foto de la region. Es SOLO la tapa de esta ficha: la tarjeta
// del mapa y la foto que Lautaro carga en el panel no se tocan.
// La usan las dos: la tapa de la ficha (con la carpeta adelante) y la tarjeta
// del mapa (que arma la ruta sola, por eso va el nombre pelado).
static string FotoWeb(string clave, string foto)
    => clave == "termas-de-jordan" ? "/web/img/yungas-portada.jpg" : foto;

static string FotoTarjetaWeb(string clave, string foto)
    => clave == "termas-de-jordan" ? "yungas-portada.jpg" : foto;

// En qué región cae cada experiencia. Es la MISMA tabla que el mapa de la portada
// (la constante LUGARES de wwwroot/web/index.html), copiada acá para agrupar los
// enlaces del pie de cada ficha. Si se da de alta una experiencia nueva hay que
// anotarla en los dos lados; si falta acá no se rompe nada, cae al final en
// "Más experiencias".
//
// El segundo valor es para las travesías que cruzan de una región a la otra: la de
// Humahuaca y la de Tilcara arrancan en la Quebrada y terminan en las Yungas, así
// que tienen que aparecer también cuando alguien está mirando una ficha de la selva.
static (string Reg, string Reg2) RegionDeClave(string clave) => clave switch
{
    "atardecer-en-las-salinas"            => ("puna",     ""),
    "recorriendo-la-quebrada"             => ("quebrada", ""),
    "inca-cueva-express"                  => ("quebrada", ""),
    "conociendo-la-quebrada"              => ("quebrada", ""),
    "iruya-nazareno"                      => ("quebrada", ""),
    "humahuaca-yungas"                    => ("quebrada", "yungas"),
    "tilcara-calilegua"                   => ("quebrada", "yungas"),
    "cascada-santuyoc-y-angosto-de-jaire" => ("valles",   ""),
    "ruta-de-lagunas-y-termas"            => ("valles",   ""),
    "especial-the-canuto-glamping"        => ("valles",   ""),
    "especial-la-sala"                    => ("valles",   ""),
    "termas-de-jordan"                    => ("yungas",   ""),
    "yungas-express"                      => ("yungas",   ""),
    "conociendo-las-yungas"               => ("yungas",   ""),
    "especial-ecolodge-de-la-selva"       => ("yungas",   ""),
    "especial-finca-la-fe"                => ("yungas",   ""),
    _                                     => ("",         "")
};

// El rótulo de cada grupo. Los nombres de las regiones son los mismos del mapa.
static string NombreRegion(string r) => r switch
{
    "yungas"   => "Yungas",
    "quebrada" => "Quebrada",
    "valles"   => "Valles",
    "puna"     => "Puna",
    _          => "Más experiencias"
};

app.MapGet("/excursiones/{clave}", (string clave, AppDbContext db, HttpContext ctx) =>
{
    var e = db.ExcursionesWeb.FirstOrDefault(x => x.Activa && x.Clave == clave);

    // Si la clave no existe (o la excursión se dio de baja), antes mandábamos al inicio
    // para no darle un 404 feo a alguien que llegó de Google con un link viejo. El
    // problema es que para Google eso es un "soft 404": pide una dirección que no
    // existe y el servidor le contesta "todo bien" (200) con la portada. Así termina
    // indexando direcciones inventadas y repartiendo la autoridad del sitio entre
    // copias de la home.
    //
    // Ahora se contesta 404 de verdad, pero con una página linda que ofrece la salida:
    // el visitante ve las experiencias que SÍ existen en vez de un cartel del servidor.
    if (e == null)
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return Results.Content(Pagina404Html(db), "text/html; charset=utf-8");
    }

    var c = db.ContenidoWeb.FirstOrDefault() ?? new Wamani.Reservas.Models.ContenidoWeb();
    var wpp = string.IsNullOrWhiteSpace(c.Whatsapp) ? "5491178898516" : c.Whatsapp;

    // Las demás experiencias, para enlazarlas al pie. Sin esto la ficha es un callejón
    // sin salida: el que llega de Google buscando "cascada de santuyoc" ve UNA excursión
    // y no se entera de que hay otras doce. Y a Google le da un camino para recorrer el
    // sitio entero desde cualquier ficha, que es como reparte la autoridad entre ellas.
    var otras = db.ExcursionesWeb
        .Where(x => x.Activa && x.Clave != e.Clave && x.Clave != "")
        .OrderBy(x => x.Orden)
        .Select(x => new { x.Clave, x.Nombre, x.Chip, x.EsSelecta })
        .ToList();

    string Esc(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");
    string[] Lineas(string s) => (s ?? "").Replace("\r", "")
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    // Lista <li> a partir de un campo de varias líneas del panel. Si está vacío
    // devuelve "" y más abajo la sección entera no se dibuja.
    string Items(string s)
    {
        var ls = Lineas(s);
        return ls.Length == 0 ? "" : string.Concat(ls.Select(x => "<li>" + Esc(x) + "</li>"));
    }
    string Bloque(string tituloHtml, string html) =>
        string.IsNullOrEmpty(html) ? "" : $"<h2>{tituloHtml}</h2><ul>{html}</ul>";

    var url = "https://wamaniturismo.com/excursiones/" + Uri.EscapeDataString(e.Clave);
    // La base guarda SOLO el nombre del archivo ("iruya-2.webp"); las fotos se sirven en
    // /web/img. Hay que poner esa carpeta adelante: sin ella el navegador la buscaba al
    // lado de esta página (/excursiones/iruya-2.webp) y no la encontraba.
    // La tapa de ESTA página puede ser distinta de la de la tarjeta: acá va a todo el
    // ancho y una foto vertical queda chica en el medio. Si no hay una cargada aparte,
    // se usa la de siempre.
    var fotoTapa = FotoWeb(clave, string.IsNullOrWhiteSpace(e.FotoFicha) ? e.Foto : e.FotoFicha);
    var foto = string.IsNullOrWhiteSpace(fotoTapa)
        ? "/logo/wamani-icono-512.png"
        : (fotoTapa.StartsWith("http") || fotoTapa.StartsWith("/")) ? fotoTapa : "/web/img/" + fotoTapa;
    var fotoAbs = foto.StartsWith("http") ? foto : "https://wamaniturismo.com" + foto;

    // Las otras fotos cargadas desde el panel, sin repetir la de portada. Con ellas se
    // arma la portada partida en dos (queda mucho mejor con las fotos verticales, que
    // a lo ancho se recortan media imagen) y, si sobran, se intercalan mientras se lee.
    string Ruta(string f) => (f.StartsWith("http") || f.StartsWith("/")) ? f : "/web/img/" + f;
    // Con una tapa propia cargada, la página se queda SÓLO con ella: las otras fotos
    // son las de la galería de la ventana, donde se ven enteras y se pasan de a una.
    // Repetirlas acá, cortadas y una abajo de la otra, no suma.
    var galeria = !string.IsNullOrWhiteSpace(e.FotoFicha)
        ? new List<string>()
        : (e.Fotos ?? "")
            .Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Ruta)
            .Where(f => f != foto)
            .ToList();

    // Portada: UNA sola foto, entera y a todo el ancho. Nunca dos partidas al medio
    // y nunca recortada: la foto se eligió por lo que muestra y el recorte se lleva
    // justo eso. Si hay más fotos cargadas, van más abajo, de a una.
    var tapa = $"""<div class="tapa"><img src="{Esc(foto)}" alt="{Esc(e.Nombre)}"></div>""";

    // Las que sobran se van intercalando a lo largo de la página, para que leer no sea
    // un paredón de texto. Hoy casi todas las excursiones tienen una sola foto cargada:
    // cuando se suban más desde el panel, aparecen solas acá.
    var sueltas = galeria.ToList();
    string FotoSuelta(int i) => i < sueltas.Count
        ? $"""<figure class="foto-larga"><img src="{Esc(sueltas[i])}" alt="{Esc(e.Nombre)}" loading="lazy"></figure>"""
        : "";
    // El título de la pestaña y del resultado de Google. Se le agrega "Jujuy" porque
    // casi nadie busca el nombre pelado: busca el lugar.
    // Se corta cerca de los 60 caracteres en el resultado de Google, así que el agregado
    // es corto: la palabra que describe qué es, y el lugar.
    // ═══ El color de la ficha ═══
    // Cada excursión y cada travesía se pinta con los dos tonos de SU folleto en
    // PDF, para que la página y el PDF impreso sean la misma pieza. Primero el
    // fondo, después el panel (el escalón más claro, el de las tarjetas).
    // Las Wamani Selecta NO están en la lista a propósito: van siempre con el
    // verde oscuro de siempre, que es parte de lo que las distingue.
    var paletas = new Dictionary<string, (string fondo, string panel)>
    {
        ["recorriendo-la-quebrada"]             = ("#3a1518", "#5a2a22"),
        ["conociendo-la-quebrada"]              = ("#45161c", "#6b2a2a"),
        ["inca-cueva-express"]                  = ("#4a1c17", "#6a2e22"),
        ["atardecer-en-las-salinas"]            = ("#1b1c44", "#303169"),
        ["cascada-santuyoc-y-angosto-de-jaire"] = ("#2b2610", "#50461c"),
        ["termas-de-jordan"]                    = ("#0d2a26", "#15463f"),
        ["ruta-de-lagunas-y-termas"]            = ("#0f2a37", "#1d4a5e"),
        ["conociendo-las-yungas"]               = ("#1f2c1a", "#33452b"),
        ["yungas-express"]                      = ("#1f2c1a", "#33452b"),
        ["humahuaca-yungas"]                    = ("#2b1727", "#3e2a39"),
        ["tilcara-calilegua"]                   = ("#3a1a10", "#1e3a24"),
        ["iruya-nazareno"]                      = ("#4a1712", "#33304a"),
    };
    var colFondo = "#131c18";
    var colPanel = "#1c2a24";
    if (paletas.TryGetValue(e.Clave ?? "", out var pal)) { colFondo = pal.fondo; colPanel = pal.panel; }

    var queEs = e.EsTravesia ? " — Travesía en Jujuy" : " — Excursión en Jujuy";
    var tituloBase = e.Nombre + (e.Nombre.Contains("Jujuy", StringComparison.OrdinalIgnoreCase)
        ? "" : queEs);
    // Google corta el título cerca de los 60 caracteres. Con un nombre largo como
    // "Cascada Santuyoc y Angosto de Jaire", sumarle " | Wamani Turismo" daba 73 y el
    // resultado salía cortado justo en la parte útil. Cuando no entra, se saca la
    // marca: lo que no puede faltar es el nombre y la palabra que la gente busca.
    // Si la ficha tiene cargado un "Título para Google" desde el panel, manda ese tal
    // cual: esta escrito a mano para entrar en los 60 caracteres y para decir lo que
    // hace clickear (el almuerzo, el traslado, el hospedaje). Si esta vacio, se arma
    // solo con el nombre, como siempre.
    // ── El idioma de esta dirección ──────────────────────────────────────────────
    //
    // La ficha vive en cuatro direcciones: la de siempre (castellano) y ?lang=en, fr
    // y pt. El cuerpo lo traduce idiomas.js en el navegador, pero el título, la
    // descripción y el idioma declarado los arma el servidor, y hasta ahora salían
    // siempre en castellano: Google leía cuatro páginas iguales y se quedaba con una.
    //
    // La regla: un idioma "existe" sólo si tiene cargado su título desde el panel. Si
    // existe, esa dirección se declara a sí misma como canónica y se ofrece como
    // alternativa; si no, cae al castellano y apunta a la dirección española. Nunca se
    // declara como versión propia una página sin traducir: eso le daría a Google
    // cuatro copias y haría que muestre menos, no más.
    var idiomaPedido = ctx.Request.Query["lang"].ToString().Trim().ToLowerInvariant();
    string TitEn = (e.TituloSeoEn ?? "").Trim(), TitFr = (e.TituloSeoFr ?? "").Trim(), TitPt = (e.TituloSeoPt ?? "").Trim();
    bool HayEn = TitEn.Length > 0, HayFr = TitFr.Length > 0, HayPt = TitPt.Length > 0;
    var idioma = "es";
    if (idiomaPedido == "en" && HayEn) idioma = "en";
    else if (idiomaPedido == "fr" && HayFr) idioma = "fr";
    else if (idiomaPedido == "pt" && HayPt) idioma = "pt";
    var urlIdioma = idioma == "es" ? url : url + "?lang=" + idioma;
    var htmlLang = idioma == "es" ? "es-AR" : idioma;
    var ogLocale = idioma == "en" ? "en_US" : idioma == "fr" ? "fr_FR" : idioma == "pt" ? "pt_BR" : "es_AR";

    var tituloPropio = (idioma == "en" ? TitEn : idioma == "fr" ? TitFr : idioma == "pt" ? TitPt
                        : (e.TituloSeo ?? "").Trim());
    var titulo = tituloPropio.Length > 0
        ? tituloPropio
        : (tituloBase + " | Wamani Turismo").Length <= 60
            ? tituloBase + " | Wamani Turismo"
            : tituloBase;
    // Descripción para el resultado de Google: Google recorta cerca de 160 caracteres.
    var resumen = (idioma == "en" ? (e.ResumenEn ?? "") : idioma == "fr" ? (e.ResumenFr ?? "")
                   : idioma == "pt" ? (e.ResumenPt ?? "") : (e.Resumen ?? "")).Trim();
    if (resumen.Length == 0) resumen = (e.Resumen ?? "").Trim();
    // Si hay que recortar, se corta en el último espacio y no en el carácter 152: antes
    // el resultado de Google terminaba en "el refugio de una famil…".
    var desc = resumen;
    if (desc.Length > 155)
    {
        var tajo = desc.Substring(0, 152);
        var esp = tajo.LastIndexOf(' ');
        if (esp > 110) tajo = tajo.Substring(0, esp);
        tajo = tajo.TrimEnd(' ', ',', ';', ':', '.', '·', '-', '—');
        // Y no terminar en una palabra que no dice nada ("...el refugio de una…"):
        // se le saca la última hasta que cierre en algo con sentido.
        var vacias = new[] { "de", "del", "la", "las", "el", "los", "un", "una", "unos",
                             "unas", "y", "o", "con", "en", "a", "al", "por", "para", "su",
                             "sus", "que", "desde", "hasta", "sobre", "entre", "the", "of" };
        for (var i = 0; i < 3; i++)
        {
            var corte = tajo.LastIndexOf(' ');
            if (corte <= 110) break;
            if (!vacias.Contains(tajo.Substring(corte + 1).ToLowerInvariant())) break;
            tajo = tajo.Substring(0, corte).TrimEnd(' ', ',', ';', ':', '.', '·', '-', '—');
        }
        desc = tajo + "…";
    }
    if (string.IsNullOrWhiteSpace(desc))
        desc = e.Nombre + " con Wamani Turismo: guías locales y grupos reducidos en Jujuy.";

    // Las alternativas que se declaran: siempre la española y x-default, y cada idioma
    // que tenga su título cargado.
    var alternativas = new System.Text.StringBuilder();
    alternativas.Append("<link rel=\"alternate\" hreflang=\"es\" href=\"" + Esc(url) + "\">\n");
    if (HayEn) alternativas.Append("<link rel=\"alternate\" hreflang=\"en\" href=\"" + Esc(url) + "?lang=en\">\n");
    if (HayFr) alternativas.Append("<link rel=\"alternate\" hreflang=\"fr\" href=\"" + Esc(url) + "?lang=fr\">\n");
    if (HayPt) alternativas.Append("<link rel=\"alternate\" hreflang=\"pt\" href=\"" + Esc(url) + "?lang=pt\">\n");
    alternativas.Append("<link rel=\"alternate\" hreflang=\"x-default\" href=\"" + Esc(url) + "\">");
    var hreflangs = alternativas.ToString();
    // Texto distinto al de la web principal a propósito: es la única forma de saber, al
    // leer el WhatsApp, si la consulta salió de estas páginas nuevas o del sitio de siempre.
    var msg = Uri.EscapeDataString("¡Hola! Estuve viendo la página de " + e.Nombre + " y quiero consultar.");


    // ── SEO de los encabezados ────────────────────────────────────────────────
    // El nombre propio ("Conociendo las Yungas") no es lo que la gente escribe en
    // Google: escribe "excursion yungas jujuy". Por eso el H1 lleva el nombre y
    // debajo, en chico, la frase que sí se busca, y cada H2 apunta a una búsqueda
    // distinta en vez de repetir cinco veces la misma palabra, que es justo lo que
    // Google penaliza.
    // Iruya-Nazareno transcurre en Salta, no en Jujuy: la zona no puede ir fija.
    var zona = (e.Clave ?? "").Contains("iruya") ? "Salta" : "Jujuy";
    var esTrav = e.EsTravesia;
    var art = esTrav ? "la travesía" : "la excursión";
    // El Chip dice "Travesía · 5 días", "3 días" o "Día completo"; nos quedamos
    // sólo con la duración para armar la frase.
    var durTxt = (e.Chip ?? "").Replace("Travesía · ", "").Replace("Travesía", "").Trim();
    if (durTxt.Length == 0) durTxt = esTrav ? "varios días" : "un día";
    durTxt = char.ToLower(durTxt[0]) + durTxt.Substring(1);
    // El resumen de la de un dia habla de la region y no de las termas, por lo
    // mismo que el nombre. Solo en castellano: las traducciones siguen su curso.
    if (idioma == "es") resumen = ResumenWeb(clave, resumen);

    var subtitulo = (esTrav ? "Travesía" : "Excursión") + " de " + durTxt +
        " en " + zona + ", Argentina";
    // Subtítulos escritos a mano, uno por experiencia. Un texto propio por página
    // rinde más en Google que la misma fórmula repetida trece veces, y además deja
    // decir el nombre del lugar que la gente realmente busca (Salinas Grandes,
    // Lagunas de Yala, Cascada Santuyoc) y no sólo el nombre de la excursión.
    // Si mañana se da de alta una experiencia nueva desde el panel y no figura acá,
    // cae sola en la frase automática de arriba: la página nunca queda sin subtítulo.
    var subManual = new Dictionary<string, string>
    {
        ["conociendo-las-yungas"]              = "Excursión de 3 días de trekking por las Yungas de Jujuy",
        ["cascada-santuyoc-y-angosto-de-jaire"]= "Excursión de día completo a la Cascada Santuyoc, Valle de Jujuy",
        ["recorriendo-la-quebrada"]            = "Excursión de día completo por la Quebrada de Humahuaca, Jujuy",
        ["conociendo-la-quebrada"]             = "Excursión de 3 días por la Quebrada de Humahuaca y la Puna",
        ["inca-cueva-express"]                 = "Excursión de 2 días a las pinturas rupestres de Inca Cueva, Jujuy",
        ["termas-de-jordan"]                   = "Excursión de día completo a las Yungas de Jujuy",
        ["ruta-de-lagunas-y-termas"]           = "Excursión de día completo a las Lagunas de Yala y Termas de Reyes",
        ["humahuaca-yungas"]                   = "Travesía de 5 días de la Quebrada de Humahuaca a las Yungas",
        ["atardecer-en-las-salinas"]           = "Excursión de día completo a las Salinas Grandes y la Quebrada",
        ["yungas-express"]                     = "Excursión de 2 días y 1 noche por las Yungas de Jujuy",
        ["tilcara-calilegua"]                  = "Travesía de trekking de 5 días y 65 km, de Tilcara a Calilegua",
        ["especial-the-canuto-glamping"]       = "Escapada de 3 días con glamping en las Yungas de Jujuy",
        ["especial-ecolodge-de-la-selva"]      = "Escapada de 3 días con ecolodge en la selva de Jujuy",
        ["iruya-nazareno"]                     = "Travesía de trekking de 5 días por Iruya y Nazareno, Salta",
        ["especial-finca-la-fe"]               = "Escapada de 4 días a las Termas del Río Jordán, Jujuy",
        ["especial-la-sala"]                   = "Escapada de 3 días en una casona histórica de Lozano, Jujuy",
    };
    if (subManual.TryGetValue(e.Clave ?? "", out var subPropio)) subtitulo = subPropio;
    var nomSpan      = " <span class=\"h2-nom\">" + Esc(NombreWeb(clave, e.Nombre)) + "</span>";
    var h2Itinerario = "Itinerario de " + art + nomSpan;

    // --- Las tres de las Yungas cambian de circuito segun la epoca del año ---
    // De mayo a diciembre funcionan las Termas de Jordan. De diciembre a mayo
    // llueve fuerte y cierran, asi que el recorrido pasa a la Fuente del Jaguar,
    // el Refugio del Tapir y el Cañon de los Loros. Es la misma excursion, los
    // mismos dias y el mismo precio: lo unico que cambia es por donde se camina,
    // y por eso va en la misma ficha y no como una excursion aparte.
    // El itinerario de epoca humeda vive aca y NO en la base: si manana hay que
    // tocarlo, se toca en este diccionario.
    var itinHumedo = clave switch
    {
        "termas-de-jordan" => string.Join("\n", new[]{ "Salida 8:00 desde San Salvador de Jujuy, con snacks en el camino por la Ruta Provincial 83.", "11:30 · Llegada a San Francisco y caminata guiada por la Fuente del Jaguar, el Refugio del Tapir y el Cañón de los Loros.", "Tres circuitos sobre el lecho del río Jordán, en un radio de unos 800 metros. Alrededor de 3 horas de trekking, dificultad media a baja.", "14:30 · Almuerzo en San Francisco. No incluido.", "16:00 · Regreso, con llegada entre las 19:30 y las 20:00." }),
        "yungas-express" => string.Join("\n", new[]{ "Día 1 · Salida 8:00 y traslado a San Francisco por la Ruta Provincial 83.", "Día 1 · Fuente del Jaguar, Refugio del Tapir y Cañón de los Loros: tres circuitos sobre el lecho del río Jordán.", "Día 1 · Almuerzo en San Francisco, check-in y por la tarde trekking al Ojo de Agua. Cena incluida en restaurante local.", "Día 2 · Desayuno y regreso por la Ruta Provincial 83.", "Día 2 · Parque Nacional Calilegua: senderos Nuestra Selva, Somos Selva, Seres Fantásticos y Bosque del Cielo. 2 h 30 de caminatas.", "Día 2 · Llegada a San Salvador de Jujuy a las 17:30." }),
        "conociendo-las-yungas" => string.Join("\n", new[]{ "Día 1 · Salida 8:00 hacia San Francisco por la Ruta Provincial 83, con snacks en el camino.", "Día 1 · Fuente del Jaguar, Refugio del Tapir y Cañón de los Loros. De 3 a 4 horas de trekking, dificultad moderada.", "Día 1 · Almuerzo, check-in y tarde libre. Cena regional incluida en el puesto.", "Día 2 · Mirador de la Cruz y Toma de Agua por la mañana.", "Día 2 · 15:30 · Cueva del Toro, alrededor de 3 horas con guía local. Cena incluida.", "Día 3 · Parque Nacional Calilegua: Nuestra Selva, Somos Selva, Seres Fantásticos y Bosque del Cielo. 2 h 15 de caminatas.", "Día 3 · Regreso a San Salvador de Jujuy, con llegada alrededor de las 19:30." }),
        _ => ""
    };
    // Se puede compartir la ficha ya abierta en una epoca:
    //   /excursiones/termas-de-jordan?epoca=humeda
    // Sirve para contestarle a alguien que ya dijo cuando viaja. El canonical
    // sigue apuntando a la direccion limpia, asi que para Google es UNA sola
    // pagina y no dos, y no se parte el posicionamiento.
    var epocaQ = ctx.Request.Query["epoca"].ToString();
    var epocaPedida = (epocaQ == "humeda" || epocaQ == "seca") ? epocaQ : "";

    // El itinerario de epoca seca de las Yungas tambien vive aca y no en la base,
    // por el mismo motivo que el humedo: en la base esta el texto corto que usa
    // el comprobante de reserva, y la ficha web necesita el detalle con horarios.
    // Tocandolo aca no se mueve nada del sistema de reservas. Si manana una de
    // estas tres cambia de horario, se cambia en este diccionario.
    var itinSecoYungas = clave switch
    {
        "conociendo-las-yungas" => string.Join("\n", new[]{
            "Día 1 · Salida 9:00 desde San Salvador de Jujuy por la Ruta Provincial 83.",
            "Día 1 · Llegada a San Francisco entre las 11:30 y las 12:00. Almuerzo y tiempo libre.",
            "Día 1 · 15:00 · Trekking a las Cuevas del Toro con guía local.",
            "Día 1 · 21:00 · Cena incluida en restaurante.",
            "Día 2 · 7:00 · Trekking a las Termas del Jordán, de 5 a 6 horas. La joya de la travesía.",
            "Día 2 · 21:00 · Cena incluida en restaurante.",
            "Día 3 · 9:00 · Fuente del Jaguar, Refugio del Tapir y Cañón de los Loros.",
            "Día 3 · Regreso a San Salvador de Jujuy." }),
        _ => ""
    };
    var itinSeco = !string.IsNullOrWhiteSpace(itinSecoYungas)
        ? itinSecoYungas
        : (string.IsNullOrWhiteSpace(e.ItinerarioLargo) ? e.Itinerario : e.ItinerarioLargo);
    var itinerarioBloque = string.IsNullOrWhiteSpace(itinHumedo)
        ? Bloque(h2Itinerario, Items(itinSeco))
        : "<div class=\"epocas\" data-inicial=\"" + epocaPedida + "\">"
        + "<p class=\"epocas-tit\">¿Cuándo viajás?</p>"
        + "<div class=\"epocas-pills\">"
        + "<button type=\"button\" class=\"ep\" data-ep=\"seca\">Mayo a diciembre<small>Época seca</small></button>"
        + "<button type=\"button\" class=\"ep\" data-ep=\"humeda\">Diciembre a mayo<small>Época húmeda</small></button>"
        + "</div><p class=\"epocas-aviso\" id=\"ep-aviso\"></p></div>"
        // Cada epoca lleva su propia foto abajo del itinerario, para que se vea
        // de que se esta hablando sin tener que leerlo todo: la pileta de las
        // termas en la seca, el canon en la humeda.
        + "<div class=\"ep-cont\" data-ep=\"seca\">"
        +   Bloque(h2Itinerario + "<span class=\"itin-epoca\">Mayo a diciembre · Época seca</span>", Items(itinSeco))
        +   "<div class=\"foto-epoca\"><img src=\"/web/img/yungas-seca.jpg\""
        +   " alt=\"Termas de Jordán, en las Yungas de Jujuy\" loading=\"lazy\" decoding=\"async\"></div>"
        + "</div>"
        + "<div class=\"ep-cont\" data-ep=\"humeda\">"
        +   Bloque(h2Itinerario + "<span class=\"itin-epoca\">Diciembre a mayo · Época húmeda</span>", Items(itinHumedo))
        +   "<div class=\"foto-epoca\"><img src=\"/web/img/yungas-humeda.jpg\""
        +   " alt=\"Cañón de los Loros, en las Yungas de Jujuy\" loading=\"lazy\" decoding=\"async\"></div>"
        + "</div>";

    var h2Incluye    = "Qué incluye " + art;
    var h2Llevar     = "Qué llevar a " + (esTrav ? "una travesía" : "una excursión") + " en " + zona;
    var h2Faq        = "Preguntas frecuentes sobre " + art + nomSpan;
    var h2Otras      = "Otras excursiones y travesías en Jujuy";
    var llevar = string.IsNullOrWhiteSpace(e.Llevar)
        ? "" : "<h2>" + Esc(h2Llevar) + "</h2><p class='resumen'>" + Esc(e.Llevar) + "</p>";
    var datos = Lineas(e.Datos);
    var chips = string.Concat(datos.Select(d => $"<span class=\"dato\">{Esc(d)}</span>"));
    var plazo = e.EsTravesia ? 7 : 4;
    var tipo = e.EsTravesia ? "travesía" : "excursión";

    // La duración y la salida, sacadas de la línea de datos. Se calculan acá arriba
    // porque las usan tanto la ficha para Google como las preguntas frecuentes.
    // Los emojis van como texto y no como carácter: 🕐, 🚌 y 🗓 están fuera del rango
    // básico de Unicode y en C# no entran en un literal de un solo carácter.
    var duracion = (datos.FirstOrDefault(d => d.Contains("🕐") || d.Contains("🗓")) ?? "")
        .Replace("🕐", "").Replace("🗓️", "").Replace("🗓", "").Trim();
    // Red de seguridad: hay excursiones cargadas sin el emoji (los Especiales del
    // EcoLodge y de Finca la Fé dicen "3 días y 2 noches" a secas). Sin esto se
    // quedaban sin la pregunta de cuánto dura, que es la que más se busca.
    // Y la última red: el rótulo de la tarjeta (Chip). The Canuto Glamping está
    // cargado sin ninguna línea de datos y es lo único que dice que son tres días.
    if (duracion.Length == 0)
        duracion = (datos.Concat(new[] { e.Chip ?? "" }).FirstOrDefault(d =>
            d.Contains("día", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("noche", StringComparison.OrdinalIgnoreCase) ||
            d.Contains(" hs", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("hora", StringComparison.OrdinalIgnoreCase)) ?? "").Trim();
    var salida = (datos.FirstOrDefault(d => d.Contains("🚌")) ?? "").Replace("🚌", "").Trim();

    // ¿Es un producto de varios días? El tilde de travesía NO alcanza: Inca Cueva
    // Express, Yungas Express, Conociendo la Quebrada y los cuatro Especiales son
    // excursiones de 2, 3 y 4 días. Hasta el 13/11/2026 todas ésas se le declaraban
    // a Google como "Excursión de un día". Lo decide el texto de la duración, que es
    // lo que ya está cargado, mirando cualquiera de las líneas de datos.
    var variosDias = e.EsTravesia || datos.Concat(new[] { e.Chip ?? "" }).Any(d =>
        d.Contains("noche", StringComparison.OrdinalIgnoreCase) ||
        System.Text.RegularExpressions.Regex.IsMatch(d, @"(?<![\d,.])([2-9]|[1-9]\d)\s*d[íi]as",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    // ¿Tiene comidas principales incluidas? La fuente de verdad es la lista de
    // «Qué incluye» que ya está cargada; no hay que marcar nada aparte.
    var conComidas = new[] { "desayuno", "almuerzo", "cena", "pensión" }
        .Any(c => (e.Incluye ?? "").Contains(c, StringComparison.OrdinalIgnoreCase));


    // Ficha para Google en su propio formato (JSON-LD). Es lo que le permite mostrar
    // el resultado enriquecido con nombre, foto y a qué agencia pertenece.
    var ficha = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "TouristTrip",
        ["name"] = e.Nombre,
        ["description"] = resumen,
        ["url"] = url,
        ["image"] = fotoAbs,
        ["touristType"] = e.EsTravesia ? "Trekking y travesías de varios días"
                          : variosDias ? "Excursión de varios días" : "Excursión de un día",
        ["provider"] = new Dictionary<string, object>
        {
            ["@type"] = "TravelAgency",
            ["name"] = "Wamani Turismo",
            ["url"] = "https://wamaniturismo.com/",
            ["areaServed"] = "Jujuy, Argentina"
        }
    }, new System.Text.Json.JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    // Las migas de pan ("Wamani Turismo › Iruya – Nazareno"). Google las muestra ARRIBA
    // del resultado, en lugar de la dirección pelada: se entiende mejor de dónde viene
    // la página y deja claro que es parte del sitio y no algo suelto.
    var migas = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "BreadcrumbList",
        ["itemListElement"] = new object[]
        {
            new Dictionary<string, object>
            {
                ["@type"] = "ListItem", ["position"] = 1,
                ["name"] = "Wamani Turismo", ["item"] = "https://wamaniturismo.com/"
            },
            new Dictionary<string, object>
            {
                ["@type"] = "ListItem", ["position"] = 2,
                ["name"] = e.Nombre, ["item"] = url
            }
        }
    }, new System.Text.Json.JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    // Los enlaces a las demás, armados acá afuera para no complicar el texto de la página.
    //
    // Van AGRUPADOS POR REGIÓN y arriba de todo la región de esta ficha. Antes salían las
    // quince seguidas en el orden del panel: el que llegaba de Google buscando las Yungas
    // tenía que escarbar entre Salinas y el Hornocal para encontrar las otras dos de la
    // selva, que es justo lo que ya demostró que le interesa. El orden de abajo es
    // siempre el mismo (Quebrada, Valles, Yungas, Puna) para que la página no cambie de
    // forma de una ficha a la otra.
    // Las de Wamani Selecta llevan el sello abajo de todo, igual que las tarjetas de la
    // portada y que los folletos: en una lista de quince nombres parejos no se nota que
    // son otra cosa, y la línea premium se vende justamente por eso.
    string Tarjeta(string cl, string nom, string chip, bool selecta) =>
        "<a class=\"otra" + (selecta ? " otra-selecta" : "") + "\" href=\"/excursiones/"
        + Uri.EscapeDataString(cl) + "\">" +
        "<span class=\"otra-n\">" + Esc(NombreWeb(cl, nom)) + "</span>" +
        "<span class=\"otra-c\">" + Esc(chip) + "</span>" +
        (selecta ? "<span class=\"otra-sel\">Wamani Selecta</span>" : "") + "</a>";

    var regFicha = RegionDeClave(e.Clave).Reg;
    var ordenReg = new List<string> { "quebrada", "valles", "yungas", "puna", "" };
    if (regFicha != "") { ordenReg.Remove(regFicha); ordenReg.Insert(0, regFicha); }

    var yaPuesta = new HashSet<string>();
    var otrasHtml = "";
    foreach (var r in ordenReg)
    {
        // En el grupo de esta ficha entran también las travesías que cruzan hasta acá
        // aunque arranquen en otra región; después no se repiten más abajo.
        var dentro = otras.Where(o => !yaPuesta.Contains(o.Clave)
                                   && (RegionDeClave(o.Clave).Reg == r
                                       || (r == regFicha && r != "" && RegionDeClave(o.Clave).Reg2 == r)))
                          .ToList();
        if (dentro.Count == 0) continue;
        foreach (var o in dentro) yaPuesta.Add(o.Clave);
        otrasHtml += "<h3 class=\"otras-reg\">" + Esc(NombreRegion(r)) + "</h3>"
                   + "<div class=\"otras\">"
                   + string.Concat(dentro.Select(o => Tarjeta(o.Clave, o.Nombre, o.Chip, o.EsSelecta)))
                   + "</div>";
    }
    var otrasBloque = otras.Count == 0 ? "" : "<h2>" + Esc(h2Otras) + "</h2>" + otrasHtml;

    // ═══════════════════════════════════════════════════════════════════
    //  Las preguntas frecuentes.
    //
    //  Es lo que más rinde de toda la página y lo único que los documentos de cada
    //  excursión no tenían. Google las levanta y las muestra como respuesta directa
    //  en el buscador, desplegables, ocupando el doble de alto que un resultado común.
    //
    //  Se arman solas con lo que ya está cargado (la duración, la salida, el plazo de
    //  pago) más las reglas de la casa, que son iguales para todas. Nadie tiene que
    //  escribirlas excursión por excursión.
    // ═══════════════════════════════════════════════════════════════════

    // Qué comida está incluida. Es la única respuesta que cambia según el producto:
    // en las excursiones los snacks son del traslado; en Humahuaca – Yungas, sólo los
    // del traslado del primer día; en las otras dos travesías se acompaña con snacks
    // y frutas de punta a punta.
    var comida = !e.EsTravesia
        // Las excursiones que SÍ dan de comer (las de varios días y las de un día con
        // almuerzo) decían que las comidas no estaban incluidas. Eran ocho fichas
        // contestándole eso a Google con cenas y desayunos cargados. Arreglado 13/11/2026.
        ? conComidas
            ? "Las comidas incluidas son las que figuran en «Qué incluye». Además, durante los traslados te acompañamos con snacks y refrigerios."
            : "Durante el traslado te acompañamos con snacks y refrigerios. Las comidas principales no están incluidas salvo que se aclare en «Qué incluye»."
        : e.Clave == "humahuaca-yungas"
            ? "Te acompañamos con snacks durante el traslado del primer día. El resto de las comidas es el que figura en «Qué incluye»."
            : "Durante toda la travesía te acompañamos con snacks y frutas. Las comidas principales son las que figuran en «Qué incluye».";

    var preguntas = new List<(string P, string R)>();
    if (duracion != "")
        preguntas.Add(($"¿Cuánto dura {(e.EsTravesia ? "la travesía" : "la excursión")}?",
            $"{duracion}." + (salida != "" ? $" El inicio es: {salida}." : "")));
    preguntas.Add(("¿Desde dónde sale?",
        (salida != "" ? $"El inicio es {salida.ToLowerInvariant()}: " : "El inicio es desde San Salvador de Jujuy: ") +
        "pasamos a buscarte por tu alojamiento o coordinamos un punto de encuentro céntrico al confirmar la reserva. " +
        "También podemos iniciar desde otro punto de la provincia, como Purmamarca, Tilcara o Humahuaca: tiene un costo adicional según el lugar y el horario, así que escribinos y lo charlamos."));
    preguntas.Add(("¿Sale todos los días?",
        "Salimos con un mínimo de 2 personas, así que en cuanto nos lo pidas armamos la salida. Escribinos con los días que tenés en Jujuy y la coordinamos."));
    preguntas.Add(("¿Qué comidas están incluidas?", comida));
    preguntas.Add(("¿Qué pasa si llueve?",
        "La salida no se suspende por lluvia. Si por una causa de fuerza mayor ajena a nosotros no pudiera realizarse — un corte o cierre de la ruta, una alerta meteorológica de las autoridades, un bloqueo o un evento de la naturaleza —, la fecha se reprograma para una nueva a coordinar entre las partes. En ese caso no se realizan devoluciones."));
    preguntas.Add(("¿Cómo se reserva?",
        $"Con una seña del 50 % del valor total. El 50 % restante se abona hasta {plazo} días antes de la fecha. Si cancelás, la seña no es reembolsable. El valor te lo pasamos por WhatsApp."));

    var faqBloque = "<h2>" + h2Faq + "</h2><div class=\"faq\">" +
        string.Concat(preguntas.Select(q =>
            "<details><summary>" + Esc(q.P) + "</summary><div class=\"faq-r\">" + Esc(q.R) + "</div></details>")) +
        "</div>";

    // Las mismas preguntas, en el formato que entiende Google.
    var faqLd = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "FAQPage",
        ["mainEntity"] = preguntas.Select(q => (object)new Dictionary<string, object>
        {
            ["@type"] = "Question",
            ["name"] = q.P,
            ["acceptedAnswer"] = new Dictionary<string, object> { ["@type"] = "Answer", ["text"] = q.R }
        }).ToArray()
    }, new System.Text.Json.JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    var html = $$"""
<!DOCTYPE html>
<html lang="{{htmlLang}}">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>{{Esc(titulo)}}</title>
<meta name="description" content="{{Esc(desc)}}">
<link rel="canonical" href="{{Esc(urlIdioma)}}">
<!-- Los idiomas de esta página. El cuerpo lo traduce idiomas.js en el navegador, pero
     cada dirección tiene que declararse para que Google la muestre a quien busca en
     ese idioma. Sólo se declara el idioma que tiene cargados su título y su
     descripción: una copia sin traducir no suma, resta. -->
{{hreflangs}}
<meta property="og:type" content="article">
<meta property="og:title" content="{{Esc(titulo)}}">
<meta property="og:description" content="{{Esc(desc)}}">
<meta property="og:image" content="{{Esc(fotoAbs)}}">
<meta property="og:url" content="{{Esc(urlIdioma)}}">
<meta property="og:locale" content="{{ogLocale}}">
<link rel="icon" href="/favicon.ico" sizes="any">
<link rel="preload" href="/fonts/wamani-titulo.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="/fonts/wamani-texto-400.woff2" as="font" type="font/woff2" crossorigin>
<script async src="https://www.googletagmanager.com/gtag/js?id=G-X04DXRSG6H"></script>
<script>
  window.dataLayer = window.dataLayer || [];
  function gtag(){dataLayer.push(arguments);}
  gtag('js', new Date());
  gtag('config', 'G-X04DXRSG6H');
</script>
<script src="/web/ads.js" defer></script>
<script type="application/ld+json">{{ficha}}</script>
<script type="application/ld+json">{{migas}}</script>
<script type="application/ld+json">{{faqLd}}</script>
<style>
:root{
  --fondo:{{colFondo}}; --panel:{{colPanel}}; --verde:#22332f; --dorado:#d8c096;
  --coral:#d2673a; --texto:#ece5d4; --texto-suave:rgba(236,229,212,.72);
  --linea:rgba(216,192,150,.18);
}
*{margin:0;padding:0;box-sizing:border-box}
/* -- Las dos tipografias de la marca, servidas por nosotros. No van por Google
      Fonts: asi no hay dos conexiones extra antes de que se vea una letra.
      Los .woff2 estan recortados: 45 KB las cuatro juntas, contra 48 KB que
      bajaba de Google. NO subir nunca el .ttf crudo (333 KB la de titulos). -- */
@font-face{font-family:"Wamani Titulo";src:url("/fonts/wamani-titulo.woff2") format("woff2");
  font-weight:400;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-300.woff2") format("woff2");
  font-weight:300;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-400.woff2") format("woff2");
  font-weight:400;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-700.woff2") format("woff2");
  font-weight:700;font-style:normal;font-display:swap}
/* HighVoltage Rough se dibuja un 30% mas ancha de lo que es la marca: SIEMPRE
   condensada al 75% (scaleX .75) y SIEMPRE en mayusculas. Debajo de ~40px se
   empasta, por eso solo la usan los titulos grandes; de ahi para abajo manda
   Moche Bold. Nunca una barra "/" en un titulo: esta fuente la dibuja como un
   garabato (usar "." o "y"). */
body{background:var(--fondo);color:var(--texto);font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;
  font-size:1.0625rem;line-height:1.62}
img{max-width:100%;display:block}
a{color:var(--dorado)}
.barra{padding:18px 22px;border-bottom:1px solid var(--linea)}
.barra a{color:var(--dorado);text-decoration:none;font-weight:600;font-size:.95rem}
.envoltorio{max-width:820px;margin:0 auto;padding:0 22px 70px}
/* PORTADA A LO ANCHO.
   Antes la foto entraba entera dentro de un recuadro angosto y los costados se
   rellenaban con una copia borrosa: quedaba flotando, chiquita y con dos franjas
   grises al costado. Ahora va de borde a borde y llena todo el ancho de la pantalla.
   Y va entera: el alto lo decide la foto, no el diseño. */
.tapa{position:relative;width:100%;background:#0d1512;line-height:0}
/* ENTERA, nunca recortada. Antes tenía un alto fijo con object-fit:cover y se
   comía la mitad de la foto. Ahora manda la foto: ocupa todo el ancho y el alto
   sale solo. */
.tapa img{display:block;width:100%;height:auto}
/* La foto de cada epoca, entera y a todo el ancho como todas. El tope de alto es
   para las verticales: a todo el ancho taparian la pantalla entera. Con contain
   se la ve COMPLETA sobre el fondo oscuro, nunca recortada; a una apaisada este
   tope no la toca porque nunca llega a ese alto. */
.foto-epoca{margin:20px auto 6px;border-radius:14px;overflow:hidden;line-height:0;
  width:max-content;max-width:100%}
.foto-epoca img{display:block;width:auto;max-width:100%;height:auto;max-height:70vh}
/* Las verticales son el único caso que no puede ir a todo el ancho: a 1400 px de
   pantalla una foto 9:16 mediría más de dos metros de alto. Se centran con un
   ancho razonable, pero tampoco se recortan. La clase la pone el JS de más abajo
   cuando la foto termina de cargar y se sabe cómo es. */
.tapa.alta img{max-width:min(100%,560px);margin:0 auto}
/* Un velo apenas perceptible arriba y abajo: despega la portada de la barra de
   navegación y del fondo, sin tapar la foto. */
.tapa::after{content:"";position:absolute;inset:0;pointer-events:none;
      background:linear-gradient(180deg,rgba(13,21,18,.30),rgba(13,21,18,0) 34%,rgba(13,21,18,.45))}
/* Las fotos que se van intercalando mientras se lee. También enteras. */
.foto-larga{margin:26px 0;border-radius:16px;overflow:hidden;background:#0d1512;line-height:0}
.foto-larga img{display:block;width:100%;height:auto}

/* ── El menú del sitio, igual que en la portada ──────────────────────────
   La ficha estaba suelta: sin menú no se podía ir al mapa, al blog ni a contacto
   sin volver primero a la home. */
.menu{position:sticky;top:0;z-index:20;background:rgba(19,28,24,.94);backdrop-filter:blur(8px);
      border-bottom:1px solid var(--linea)}
.menu-in{max-width:1180px;margin:0 auto;padding:11px 22px;display:flex;align-items:center;gap:18px}
.menu-logo{height:30px;width:auto;flex:0 0 auto}
.menu-links{display:flex;gap:17px;flex-wrap:wrap;flex:1 1 auto}
.menu-links a{color:var(--texto);text-decoration:none;font-size:.92rem;font-weight:600;opacity:.9}
.menu-links a:hover{color:var(--dorado);opacity:1}
.menu-cta{background:var(--coral);color:#fff;text-decoration:none;font-weight:700;
      padding:9px 20px;border-radius:999px;font-size:.9rem;white-space:nowrap}
/* Selector de idioma, igual que en la portada. Hasta ahora la ficha estaba fija en
   castellano: el que entraba a la home en inglés y tocaba una experiencia caía en una
   página que no podía leer, justo en la que vende. El globito en vez de la palabra
   "Idioma" (o una bandera: una bandera es un país, no un idioma). */
.sel-idioma{display:flex;align-items:center;gap:1px;flex-shrink:0}
.sel-idioma .ico-idioma{width:16px;height:16px;flex-shrink:0;margin-right:5px;
  fill:none;stroke:var(--dorado);stroke-width:1.6;stroke-linecap:round;opacity:.75}
.sel-idioma button{background:none;border:none;cursor:pointer;color:var(--texto-suave);
  font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;font-weight:700;font-size:.8rem;letter-spacing:.05em;
  padding:.34rem .46rem;border-radius:8px;line-height:1;transition:color .2s ease,background .2s ease}
.sel-idioma button + button{border-left:1px solid var(--linea)}
.sel-idioma button:hover{color:var(--dorado)}
.sel-idioma button.on{color:var(--dorado);background:rgba(216,192,150,.14)}

/* EN EL TELÉFONO, EL SELECTOR SE PLIEGA.
   Con los cuatro idiomas a la vista no quedaba lugar para el logo: la cabecera
   entraba justa y la marca se perdía. En pantalla chica se ve sólo el globito con
   el idioma actual, y los cuatro se despliegan al tocarlo. En una pantalla grande
   hay lugar de sobra, así que ahí siguen los cuatro a la vista: al que entra en
   inglés le conviene ver que su idioma está, sin tener que buscarlo. */
.sel-idioma{position:relative}
.idi-toggle{display:none}
.idi-opciones{display:flex;align-items:center;gap:1px}
@media (max-width:760px){
  .idi-toggle{
    display:inline-flex;align-items:center;gap:5px;background:none;border:none;
    cursor:pointer;color:var(--dorado);font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;
    font-weight:700;font-size:.8rem;letter-spacing:.05em;padding:.34rem .4rem;
    border-radius:8px;line-height:1;
  }
  .idi-toggle .ico-idioma{margin-right:0}
  .sel-idioma .idi-opciones{
    display:none;position:absolute;top:calc(100% + 10px);right:0;z-index:60;
    flex-direction:column;gap:2px;padding:6px;background:var(--panel);
    border:1px solid var(--linea);border-radius:12px;
    box-shadow:0 12px 30px rgba(0,0,0,.5);
  }
  .sel-idioma.abierto .idi-opciones{display:flex}
  .sel-idioma .idi-opciones .ico-idioma{display:none}
  .sel-idioma .idi-opciones button{padding:.5rem .9rem;font-size:.82rem}
  .sel-idioma .idi-opciones button + button{border-left:none}
}
@media (max-width:760px){
  .sel-idioma button{padding:.3rem .34rem;font-size:.74rem}
}
@media (max-width:760px){
  .menu-links{display:none}
  .menu-in{justify-content:space-between}
}
h1{margin-bottom:14px}
h1 .h1-nom{display:block;font-family:"Wamani Titulo",Impact,"Arial Narrow",sans-serif;font-weight:400;
  font-size:clamp(2.3rem,6.8vw,3.6rem);line-height:1.22;
  text-transform:uppercase;letter-spacing:.005em;
  transform:scaleX(.75);transform-origin:left center}
/* El H1 lleva el nombre grande y, debajo y en chico, la frase que la gente sí
   escribe en Google ("Excursión de 3 días en Jujuy"). Es una sola etiqueta h1:
   el buscador lee todo, el visitante ve el nombre y la aclaración. */
h1 .h1-sub{display:block;font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;
  font-size:.92rem;font-weight:600;letter-spacing:.01em;line-height:1.35;
  color:var(--dorado);opacity:.72;margin-top:7px;text-transform:none}
h2{font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;font-weight:700;font-size:1.32rem;color:var(--dorado);margin:32px 0 10px}
.chip{display:inline-block;background:var(--verde);border:1px solid var(--linea);color:var(--dorado);
      padding:5px 14px;border-radius:999px;font-size:.82rem;font-weight:600;margin-bottom:16px}
.resumen{font-size:1.1rem;color:var(--texto-suave)}
.datos{display:flex;flex-wrap:wrap;gap:9px;margin:20px 0}
.dato{background:var(--panel);border:1px solid var(--linea);padding:7px 14px;border-radius:12px;font-size:.9rem}
ul{padding-left:22px}
li{margin:7px 0}
.epocas{background:#F2F7F4;border:1px solid #DCE8E1;border-radius:14px;padding:16px 16px 14px;margin:26px 0 18px}
.epocas-tit{font-weight:700;margin:0 0 9px;font-size:15px;color:#1C4535}
/* La franja de meses debajo del titulo del itinerario. Hace falta porque el
   interruptor de epoca queda arriba de todo y se pierde de vista al bajar: sin
   esto se lee un recorrido sin saber a que fechas corresponde, y lo mismo le
   pasa a quien abre el enlace que le mandaron por WhatsApp. Va en crema y no en
   dorado para que no se confunda con el h2, que ya es dorado. */
.itin-epoca{display:block;font-size:.95rem;font-weight:600;color:var(--texto);
  margin-top:7px;padding-left:10px;border-left:3px solid var(--dorado);
  letter-spacing:.01em;text-transform:none}
.epocas-pills{display:flex;gap:8px}
.epocas-pills .ep{flex:1;border:0;cursor:pointer;font-family:inherit;border-radius:10px;padding:11px 8px;
  background:#fff;color:#6B7C74;font-weight:700;font-size:14.5px;line-height:1.25;transition:.18s}
.epocas-pills .ep small{display:block;font-weight:400;font-size:11.5px;opacity:.85}
.epocas-pills .ep[aria-selected=true]{background:#1C4535;color:#fff}
.epocas-aviso{margin:11px 0 0;font-size:13.5px;color:#5A4A17;background:#FFF8E3;
  border-left:3px solid #C9A227;border-radius:8px;padding:10px 12px}
.ep-cont[hidden]{display:none}
.condiciones{background:var(--panel);border:1px solid var(--linea);border-radius:16px;
             padding:18px 20px;margin-top:30px;font-size:.95rem;color:var(--texto-suave)}
/* Las preguntas frecuentes. Se abren al tocarlas, pero el texto está siempre en el
   código: Google lo lee igual aunque se vea plegado. */
.faq{border-top:1px solid var(--linea);margin-top:14px}
.faq details{border-bottom:1px solid var(--linea)}
.faq summary{cursor:pointer;list-style:none;padding:16px 34px 16px 0;position:relative;
             font-weight:700}
.faq summary::-webkit-details-marker{display:none}
.faq summary::after{content:'+';position:absolute;right:6px;top:13px;color:var(--coral);
                    font-size:21px;font-weight:700}
.faq details[open] summary::after{content:'\2212'}
.faq-r{padding:0 0 18px;color:var(--texto-suave);font-size:.97rem}
.acciones{display:flex;flex-wrap:wrap;gap:12px;margin-top:32px}
.btn{display:inline-block;padding:14px 26px;border-radius:14px;text-decoration:none;font-weight:700}
.btn-coral{background:var(--coral);color:#fff}
.btn-borde{border:1px solid var(--linea);color:var(--texto)}
.pie{border-top:1px solid var(--linea);margin-top:48px;padding-top:22px;font-size:.88rem;color:var(--texto-suave)}
.pie-legal{margin-top:14px;font-size:.78rem;line-height:1.75;color:rgba(236,229,212,.42)}
.pie-legal svg{width:13px;height:13px;vertical-align:-2px;margin-right:5px;color:var(--dorado)}
.pie-legal i{display:block;padding-left:18px;font-style:normal}
/* Las otras experiencias. En una sola columna en el celular y en dos o tres en pantallas
   grandes, sin fotos: pesan y acá lo que importa es que se vea la lista de un vistazo. */
.otras{display:grid;grid-template-columns:repeat(auto-fill,minmax(230px,1fr));gap:10px;margin-top:14px}
.otra{display:flex;flex-direction:column;gap:3px;padding:13px 16px;border-radius:14px;
      background:var(--panel);border:1px solid var(--linea);text-decoration:none}
.otra:hover{border-color:var(--dorado)}
.otra-n{color:var(--texto);font-weight:600;line-height:1.3}
.otra-c{color:var(--texto-suave);font-size:.82rem}
/* El rótulo de cada región. Chiquito y en versalitas: alcanza para separar los grupos
   sin pelearle el protagonismo a los <h2> de la página. */
.otras-reg{margin:20px 0 0;font-size:.78rem;font-weight:700;letter-spacing:.16em;
           text-transform:uppercase;color:var(--dorado)}
.otras-reg+.otras{margin-top:8px}
/* Wamani Selecta: el sello abajo de todo, separado por una línea fina, para que se lea
   como una categoría y no como un dato más de la excursión. Misma idea que las tarjetas
   de la portada y que los folletos: fondo un punto más oscuro y el dorado. */
.otra-selecta{background:rgba(0,0,0,.18);border-color:rgba(216,192,150,.38)}
.otra-sel{margin-top:7px;padding-top:7px;border-top:1px solid rgba(216,192,150,.22);
          color:var(--dorado);font-size:.7rem;font-weight:700;letter-spacing:.14em;
          text-transform:uppercase}
</style>
</head>
<body>
<!-- El mismo menú que la portada: la ficha ya no es una página suelta. -->
<header class="menu">
  <div class="menu-in">
    <a href="/" aria-label="Wamani Turismo — inicio"><img class="menu-logo" src="/web/img/logo-completo.webp" alt="Wamani Turismo"></a>
    <nav class="menu-links">
      <a href="/#experiencias">Experiencias</a>
      <a href="/#mapa">Mapa</a>
      <a href="/#porque">Quiénes somos</a>
      <a href="/blog/">Blog</a>
      <a href="/#contacto">Contacto</a>
    </nav>
    <div class="sel-idioma" role="group" aria-label="Idioma">
      <button type="button" class="idi-toggle" aria-label="Elegir idioma" aria-expanded="false"
              onclick="var s=this.closest('.sel-idioma');var a=s.classList.toggle('abierto');this.setAttribute('aria-expanded',a)">
        <svg class="ico-idioma" viewBox="0 0 24 24" aria-hidden="true">
          <circle cx="12" cy="12" r="9"/><path d="M3 12h18"/><ellipse cx="12" cy="12" rx="4" ry="9"/>
        </svg>
        <span class="idi-actual">ES</span>
      </button>
      <div class="idi-opciones">
        <svg class="ico-idioma" viewBox="0 0 24 24" aria-hidden="true">
          <circle cx="12" cy="12" r="9"/><path d="M3 12h18"/><ellipse cx="12" cy="12" rx="4" ry="9"/>
        </svg>
        <button type="button" data-lang="es" onclick="WamaniIdioma.cambiar('es')">ES</button>
        <button type="button" data-lang="en" onclick="WamaniIdioma.cambiar('en')">EN</button>
        <button type="button" data-lang="fr" onclick="WamaniIdioma.cambiar('fr')">FR</button>
        <button type="button" data-lang="pt" onclick="WamaniIdioma.cambiar('pt')">PT</button>
      </div>
    </div>
    <script>
      /* El código que se ve plegado (ES, EN...) sale del botón que idiomas.js marca
         como activo, así que no hay una segunda lista de idiomas que mantener. */
      (function () {
        var sel = document.querySelector('.sel-idioma');
        if (!sel) return;
        var act = sel.querySelector('.idi-actual');
        function sinc() {
          var b = sel.querySelector('.idi-opciones button.on');
          if (b && act) act.textContent = b.textContent.trim();
        }
        sel.addEventListener('click', function (e) {
          var ele = e.target.closest('.idi-opciones button');
          if (ele) {
            sel.classList.remove('abierto');
            var t = sel.querySelector('.idi-toggle');
            if (t) t.setAttribute('aria-expanded', 'false');
            if (act) act.textContent = ele.textContent.trim();
          }
        });
        document.addEventListener('click', function (e) {
          if (!sel.contains(e.target)) sel.classList.remove('abierto');
        });
        setTimeout(sinc, 400);
        sinc();
      })();
    </script>
    <a class="menu-cta" href="https://wa.me/{{Esc(wpp)}}?text={{msg}}" target="_blank" rel="noopener">Reservá ahora</a>
  </div>
</header>
<!-- Vuelve directo a las experiencias, no al principio de la home: el visitante
     estaba mirando excursiones y quiere seguir mirando excursiones. -->
<nav class="barra"><a href="/#experiencias">← Volver a todas las experiencias</a></nav>
{{tapa}}
<div class="envoltorio">
  <span class="chip">{{Esc(e.Chip)}}</span>
  <h1><span class="h1-nom">{{Esc(NombreWeb(clave, e.Nombre))}}</span><span class="h1-sub">{{Esc(subtitulo)}}</span></h1>
  <p class="resumen">{{Esc(resumen)}}</p>
  <div class="datos">{{chips}}</div>
  {{itinerarioBloque}}
  {{FotoSuelta(0)}}
  {{Bloque(h2Incluye, Items(e.Incluye))}}
  {{FotoSuelta(1)}}
  {{llevar}}
  {{FotoSuelta(2)}}
  {{faqBloque}}
  <div class="condiciones">
    Se reserva con una seña del 50 % y el saldo se abona hasta {{plazo}} días antes de
    realizar la {{tipo}}. En caso de cancelar, se retendrá la totalidad de la seña.
  </div>
  <div class="acciones">
    <a id="wpp" class="btn btn-coral" target="_blank" rel="noopener"
       href="https://wa.me/{{Esc(wpp)}}?text={{msg}}"
       data-excursion="{{Esc(e.Nombre)}}">💬 Consultar por WhatsApp</a>
    <a class="btn btn-borde" href="/">Ver todas las experiencias</a>
  </div>
  {{otrasBloque}}
  <p class="pie">Wamani Turismo — excursiones, trekking y travesías en Jujuy, Argentina.
  Guías locales y grupos reducidos.</p>
  <p class="pie-legal"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 2.8 20 6v5.6c0 4.5-3.2 8.2-8 9.6-4.8-1.4-8-5.1-8-9.6V6z"/><path d="m8.8 12 2.2 2.2 4.2-4.4"/></svg>Prestador de turismo activo — legajo PA-058-24, Secretaría de Turismo de Jujuy (Ley 6041).
  <i>Seguro de accidentes personales y responsabilidad civil — Evolución Seguros S.A., póliza N.º 17475.</i></p>
</div>
<script>
  // El mismo evento que mide la web grande, para que las consultas que salen de estas
  // páginas aparezcan en Analytics junto a las otras y con el nombre de la excursión.
  // El nombre viaja en un atributo (y no escrito acá adentro) para que un apóstrofo
  // en el nombre no rompa el script.

  // Una foto vertical a todo el ancho mide un disparate de alto. No se recorta
  // (eso no se hace acá): se le pone un ancho sensato y se centra. Hay que esperar
  // a que cargue para saber cómo es, y contemplar que ya esté en la caché.
  (function(){
    var im = document.querySelector('.tapa img');
    if (!im) return;
    var ver = function(){
      if (im.naturalHeight > im.naturalWidth) im.parentNode.classList.add('alta');
    };
    if (im.complete && im.naturalWidth) ver(); else im.addEventListener('load', ver);
  })();
  document.getElementById('wpp').addEventListener('click', function(){
    try { if (typeof gtag === 'function')
      gtag('event','clic_whatsapp',{ desde:'ficha', excursion:this.dataset.excursion }); } catch(e){}
  });
</script>
<!-- Traducción a inglés, francés y portugués. Son los MISMOS dos archivos que usa la
     portada, así que el contenido de las excursiones (resumen, itinerario, qué incluye,
     qué llevar) ya está traducido: no hubo que duplicar nada. Si falta un texto, ese
     queda en castellano; nunca vacío ni roto. -->
<script src="/web/idiomas-textos.js"></script>
<script src="/web/idiomas.js"></script>
<script>
/* La ficha de las tres excursiones de las Yungas trae los dos itinerarios y
   muestra uno solo. Si no viene #seca o #humeda en el enlace, lo elige el mes:
   diciembre a abril es epoca humeda. */
(function(){
  var pills=document.querySelectorAll('.epocas-pills .ep');
  if(!pills.length) return;
  var T={seca:'De mayo a diciembre es la época seca y las Termas de Jordán están abiertas.',
         humeda:'De diciembre a mayo es la época húmeda: la selva está en su punto más verde y los ríos en su mejor momento. Es cuando las cascadas bajan con todo su caudal y se aprecian como en ninguna otra época del año.'};
  function poner(t){
    pills.forEach(function(b){b.setAttribute('aria-selected', b.dataset.ep===t)});
    document.querySelectorAll('.ep-cont').forEach(function(c){c.hidden = c.dataset.ep!==t});
    document.getElementById('ep-aviso').textContent=T[t];
    history.replaceState(null,'','#'+t);
  }
  pills.forEach(function(b){ b.onclick=function(){ poner(b.dataset.ep); }; });
  var cont=document.querySelector('.epocas');
  var pedida=cont ? (cont.getAttribute('data-inicial')||'') : '';
  var h=(location.hash||'').replace('#','');
  var elegida=pedida || ((h==='humeda'||h==='seca') ? h : '');
  var m=new Date().getMonth();
  poner(elegida || ((m>=11||m<=3) ? 'humeda' : 'seca'));
})();
</script>
</body>
</html>
""";
    return Results.Content(html, "text/html; charset=utf-8");
}).AllowAnonymous();

// ═══════════════════════════════════════════════════════════════════════
//  LA COMBI: la página donde el pasajero reserva solo.
//
//  Es la primera venta del sistema sin nadie del otro lado. No cobra: guarda el lugar 24
//  horas y le da el alias para transferir. Todo lo que muestra (destinos, fechas, precio
//  y lugares libres) sale de la grilla de La Combi, así que no hay nada que actualizar a
//  mano cuando cambia un precio o se agrega una fecha.
// ═══════════════════════════════════════════════════════════════════════
// OJO: una sola ruta. "/la-combi" y "/la-combi/" son el MISMO patrón para el ruteo, así
// que registrar las dos (como se hace con /receptivo, donde la otra es un archivo suelto
// de wwwroot) deja dos caminos iguales y el pedido muere con un 500 de ambigüedad.
app.MapGet("/la-combi/", (AppDbContext db) =>
{
    var c = db.ContenidoWeb.FirstOrDefault() ?? new Wamani.Reservas.Models.ContenidoWeb();
    var wpp = string.IsNullOrWhiteSpace(c.Whatsapp) ? "5491178898516" : c.Whatsapp;

    var destinos = Wamani.Reservas.Services.CombiWeb.Armar(db);
    var html = destinos.Count == 0
        ? Wamani.Reservas.Services.CombiWeb.SinFechas(wpp)
        : Wamani.Reservas.Services.CombiWeb.Pagina(destinos, wpp);

    return Results.Content(html, "text/html; charset=utf-8");
}).AllowAnonymous();

// Acá entra la reserva que hizo el pasajero solo. Queda como una reserva de siempre,
// con origen "Web": Operativo, Finanzas y Rentabilidad la toman igual que cualquier otra.
app.MapPost("/web/combi-reserva", async (
    Wamani.Reservas.Services.CombiWeb.ReservaPost cuerpo, AppDbContext db) =>
{
  try
  {
    static object Mal(string m) => new { ok = false, error = m };

    var salida = db.SalidasCombi.FirstOrDefault(s => s.Id == cuerpo.salidaId);
    if (salida is null || !salida.SePuedeVender() || salida.Fecha.Date < DateTime.Today)
        return Results.Json(Mal("Esa fecha ya no está disponible."));

    var exc = db.Excursiones.FirstOrDefault(e => e.Id == salida.ExcursionId && e.Activa);
    if (exc is null)
        return Results.Json(Mal("Esa salida ya no está disponible."));

    var butacas = cuerpo.butacas;
    if (butacas < 1 || butacas > 40)
        return Results.Json(Mal("Revisá cuántas butacas querés."));

    // Se vuelve a contar acá, con la base en la mano: entre que cargó la página y apretó
    // el botón pudo entrar otro. Sin esto se vende la misma butaca dos veces.
    var libres = Wamani.Reservas.Services.CombiWeb.ButacasLibres(db, salida);
    if (butacas > libres)
        return Results.Json(Mal(libres <= 0
            ? "Esa salida se llenó mientras completabas los datos."
            : "Quedan " + libres + " lugar" + (libres == 1 ? "" : "es") + " en esa salida."));

    var pax = cuerpo.pasajeros ?? new List<Wamani.Reservas.Services.CombiWeb.PasajeroPost>();
    if (pax.Count != butacas)
        return Results.Json(Mal("Faltan los datos de algún pasajero."));

    string Lim(string? s, int tope)
    {
        var v = (s ?? "").Trim();
        return v.Length > tope ? v.Substring(0, tope) : v;
    }

    var nombres = new List<(string Nombre, string Dni, DateTime Nac)>();
    foreach (var p in pax)
    {
        var nom = Lim(p.nombre, 160);
        var dni = Lim(p.dni, 30);
        var nacTexto = Lim(p.nacimiento, 20);
        if (nom.Length < 3 || dni.Length < 5)
            return Results.Json(Mal("Faltan el nombre o el DNI de algún pasajero."));

        // El seguro se emite con la fecha de nacimiento: si no se entiende, no se guarda
        // a medias. Se aceptan 14/06/1994 y 1994-06-14.
        var formatos = new[] { "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "yyyy-MM-dd" };
        if (!DateTime.TryParseExact(nacTexto, formatos,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var nac))
            return Results.Json(Mal("Revisá la fecha de nacimiento: va como 14/06/1994."));
        if (nac.Year < 1900 || nac > DateTime.Today)
            return Results.Json(Mal("Revisá la fecha de nacimiento."));

        nombres.Add((nom, dni, nac));
    }

    var telefono = Lim(cuerpo.whatsapp, 60);
    var email = Lim(cuerpo.email, 160);
    if (telefono.Length < 6 || !email.Contains('@'))
        return Results.Json(Mal("Dejanos un WhatsApp y un mail para poder confirmarte."));

    var reserva = new Wamani.Reservas.Models.Reserva
    {
        ExcursionId = exc.Id,
        Excursion = exc.Nombre,
        PrecioPorPersona = exc.PrecioPorPersona,
        MinimoPersonas = exc.MinimoPersonas,
        EsTravesia = exc.EsTravesia,
        NombreCliente = nombres[0].Nombre,
        CantidadPersonas = butacas,
        Telefono = telefono,
        Email = email,
        FechaDesde = salida.Fecha.Date,
        FechaHasta = salida.Fecha.Date,
        // Antes esto guardaba Origen="Web" con el detalle "La Combi". El desplegable de
        // la pantalla de reservas no tiene "Web", así que al abrir una de estas reservas
        // el campo aparecía vacío y al guardarla se perdía de dónde vino, sin aviso.
        // Ahora se guarda el canal tal cual figura en la lista y la reserva se puede
        // abrir y volver a guardar las veces que haga falta.
        Origen = Wamani.Reservas.Models.Reserva.OrigenCombi,
        CreadaEl = Wamani.Reservas.Services.Reloj.AhoraJujuy()
    };

    db.Reservas.Add(reserva);
    await db.SaveChangesAsync();

    foreach (var p in nombres)
        db.Pasajeros.Add(new Wamani.Reservas.Models.Pasajero
        {
            ReservaId = reserva.Id,
            NombreCompleto = p.Nombre,
            Dni = p.Dni,
            FechaNacimiento = p.Nac
        });
    await db.SaveChangesAsync();

    var referencia = Wamani.Reservas.Services.CombiWeb.Referencia(reserva.Id);
    var total = exc.PrecioPorPersona * butacas;
    var plata = total.ToString("N0", new System.Globalization.CultureInfo("es-AR"));
    var (titulo, lugar) = Wamani.Reservas.Services.CombiWeb.ComoSeLlama(exc.Nombre);
    var cuando = Wamani.Reservas.Services.CombiWeb.FechaLarga(salida.Fecha);

    // El aviso para nosotros. Va con "responder a" puesto en el pasajero, así se le
    // contesta directo desde el mail.
    var detalle = string.Join("\n", nombres.Select(p =>
        "  · " + p.Nombre + " — DNI " + p.Dni + " — " + p.Nac.ToString("dd/MM/yyyy")));
    await Wamani.Reservas.Services.Correo.EnviarAsync(
        "🚐 Reserva web de La Combi — " + referencia + " · " + titulo + " " + salida.Fecha.ToString("dd/MM"),
        "Entró una reserva desde la página, todavía SIN PAGAR.\n\n" +
        "Referencia: " + referencia + "   (reserva " + reserva.Id + " en el sistema)\n" +
        "Salida: " + exc.Nombre + "\n" +
        "Fecha: " + cuando + " (" + salida.Fecha.ToString("dd/MM/yyyy") + ")\n" +
        "Butacas: " + butacas + "\n" +
        "Total: $" + plata + "\n" +
        "WhatsApp: " + telefono + "\n" +
        "Mail: " + email + "\n\n" +
        "Pasajeros:\n" + detalle + "\n\n" +
        "Tiene 24 horas para transferir. Cuando entre la plata, cargale la seña o el pago " +
        "en la reserva " + reserva.Id + ".",
        email);

    // Y el mail para el pasajero. Corto y en orden: qué le guardamos, qué tiene que
    // hacer, los datos, y cómo seguimos. Sin repetir el precio dos veces ni explicarle
    // qué es un comprobante válido: eso ya lo leyó en las condiciones si quiso.
    var cw = db.ContenidoWeb.FirstOrDefault();
    var wppLink = "https://wa.me/" +
        (string.IsNullOrWhiteSpace(cw?.Whatsapp) ? "5491178898516" : cw!.Whatsapp);

    var datosCuenta = Wamani.Reservas.Services.CombiWeb.Billetera + "\n" +
                      "Alias: " + Wamani.Reservas.Services.CombiWeb.Alias + "\n";
    if (!string.IsNullOrWhiteSpace(Wamani.Reservas.Services.CombiWeb.Cvu))
        datosCuenta += "CVU: " + Wamani.Reservas.Services.CombiWeb.Cvu + "\n";
    if (!string.IsNullOrWhiteSpace(Wamani.Reservas.Services.CombiWeb.Titular))
        datosCuenta += "Titular: " + Wamani.Reservas.Services.CombiWeb.Titular + "\n";

    await Wamani.Reservas.Services.Correo.EnviarAsync(
        "Pre-reserva de combi — " + referencia,
        "¡Hola " + nombres[0].Nombre.Split(' ')[0] + "! 👋\n\n" +
        "Te guardamos " + butacas + " butaca" + (butacas == 1 ? "" : "s") +
        " en La Combi de Wamani. 🚐\n\n" +
        "PARA CONFIRMARLO, tenés que transferir dentro de las próximas 24 horas.\n\n" +
        "Reserva: " + referencia + "\n" +
        "Salida: " + titulo + (string.IsNullOrEmpty(lugar) ? "" : " (" + lugar + ")") + "\n" +
        "Fecha: " + cuando + "\n" +
        "Total: $" + plata + "\n\n" +
        datosCuenta +
        "Referencia: " + referencia + "\n\n" +
        "Una vez recibida la transferencia, te confirmaremos la reserva por WhatsApp a la " +
        "brevedad. Si no recibimos el pago dentro de las próximas 24 horas, el lugar " +
        "volverá a quedar disponible.\n\n" +
        "Si tenés alguna duda, podés responder a este correo o escribirnos por WhatsApp: " +
        wppLink + "\n\n" +
        "Wamani Turismo · San Salvador de Jujuy",
        null, null, email);

    return Results.Json(new { ok = true, referencia, total });
  }
  catch (Exception ex)
  {
    // Al visitante nunca se le muestra una pantalla de error: el motivo queda en Render.
    Console.WriteLine("[combi-reserva] FALLO: " + ex.GetBaseException().Message);
    return Results.Json(new { ok = false, error = "No se pudo guardar la reserva. Escribinos por WhatsApp." });
  }
}).AllowAnonymous().DisableAntiforgery();

// ═══════════════════════════════════════════════════════════════════════
//  El mapa del sitio para los buscadores.
//
//  Antes era un archivo fijo en wwwroot con dos direcciones. Ahora se arma solo,
//  porque las excursiones se dan de alta y de baja desde el panel: si quedara fijo,
//  cada excursión nueva sería invisible para Google hasta que alguien se acordara
//  de editar el XML a mano. El archivo viejo se borró (si no, tapaba a este).
// ═══════════════════════════════════════════════════════════════════════
app.MapGet("/sitemap.xml", (AppDbContext db, IWebHostEnvironment env) =>
{
    const string baseUrl = "https://wamaniturismo.com";
    var hoy = DateTime.UtcNow.ToString("yyyy-MM-dd");
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
    sb.AppendLine("""<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">""");

    // Las dos páginas de siempre, cada una declarada en los cuatro idiomas.
    foreach (var (ruta, freq, prio) in new[] { ("/", "weekly", "1.0"), ("/la-combi/", "weekly", "0.9"),
                                               ("/receptivo/", "monthly", "0.8") })
    {
        sb.AppendLine("  <url>");
        sb.AppendLine($"    <loc>{baseUrl}{ruta}</loc>");
        foreach (var (idioma, sufijo) in new[] { ("es", ""), ("en", "?lang=en"), ("fr", "?lang=fr"), ("pt", "?lang=pt"), ("x-default", "") })
            sb.AppendLine($"""    <xhtml:link rel="alternate" hreflang="{idioma}" href="{baseUrl}{ruta}{sufijo}"/>""");
        sb.AppendLine($"    <changefreq>{freq}</changefreq>");
        sb.AppendLine($"    <priority>{prio}</priority>");
        sb.AppendLine("  </url>");
    }

    // "Jujuy a tu medida" es una página estática propia (wwwroot/a-medida). Va
    // aparte de las de arriba porque por ahora existe SOLO en castellano: si se
    // le declararan las versiones en otros idiomas, Google leería cuatro copias
    // iguales y terminaría mostrando menos, no más.
    sb.AppendLine("  <url>");
    sb.AppendLine($"    <loc>{baseUrl}/a-medida/</loc>");
    sb.AppendLine($"    <lastmod>{hoy}</lastmod>");
    sb.AppendLine("    <changefreq>monthly</changefreq>");
    sb.AppendLine("    <priority>0.9</priority>");
    sb.AppendLine("  </url>");


    // La política de privacidad. Prioridad baja: no la buscamos posicionar, pero tiene que
    // estar indexada porque es la dirección que piden Meta y Google para los formularios.
    sb.AppendLine("  <url>");
    sb.AppendLine($"    <loc>{baseUrl}/privacidad/</loc>");
    sb.AppendLine("    <changefreq>yearly</changefreq>");
    sb.AppendLine("    <priority>0.2</priority>");
    sb.AppendLine("  </url>");

    // Una entrada por excursión activa.
    foreach (var ex in db.ExcursionesWeb.Where(x => x.Activa).OrderBy(x => x.Orden)
                         .Select(x => new { x.Clave, x.TituloSeoEn, x.TituloSeoFr, x.TituloSeoPt }).ToList())
    {
        var clave = ex.Clave;
        if (string.IsNullOrWhiteSpace(clave)) continue;
        sb.AppendLine("  <url>");
        sb.AppendLine($"    <loc>{baseUrl}/excursiones/{Uri.EscapeDataString(clave)}</loc>");
        // Los idiomas de esta ficha. Se declara el que tiene cargado su título: la
        // página en ese idioma existe de verdad (título, descripción y dirección
        // propia). Declarar una sin traducir sería ofrecerle a Google una copia.
        var idiomas = new List<(string, string)> { ("es", "") };
        if (!string.IsNullOrWhiteSpace(ex.TituloSeoEn)) idiomas.Add(("en", "?lang=en"));
        if (!string.IsNullOrWhiteSpace(ex.TituloSeoFr)) idiomas.Add(("fr", "?lang=fr"));
        if (!string.IsNullOrWhiteSpace(ex.TituloSeoPt)) idiomas.Add(("pt", "?lang=pt"));
        idiomas.Add(("x-default", ""));
        foreach (var (idioma, sufijo) in idiomas)
            sb.AppendLine($"""    <xhtml:link rel="alternate" hreflang="{idioma}" href="{baseUrl}/excursiones/{Uri.EscapeDataString(clave)}{sufijo}"/>""");
        sb.AppendLine($"    <lastmod>{hoy}</lastmod>");
        sb.AppendLine("    <changefreq>monthly</changefreq>");
        sb.AppendLine("    <priority>0.9</priority>");
        sb.AppendLine("  </url>");
    }

    // El blog. Cada nota es una carpeta con un index.html adentro, en wwwroot/blog.
    // Se leen del disco a propósito: así una nota nueva entra sola al sitemap y no hay
    // que acordarse de tocar este archivo. Las carpetas sin index.html (la de fotos,
    // por ejemplo) se saltean. Si algo falla leyendo el disco, el sitemap sale igual
    // con el resto: es preferible un sitemap sin el blog que un sitemap caído.
    try
    {
        var raizBlog = Path.Combine(env.WebRootPath ?? "", "blog");
        if (Directory.Exists(raizBlog))
        {
            sb.AppendLine("  <url>");
            sb.AppendLine($"    <loc>{baseUrl}/blog/</loc>");
            sb.AppendLine("    <changefreq>weekly</changefreq>");
            sb.AppendLine("    <priority>0.7</priority>");
            sb.AppendLine("  </url>");

            foreach (var carpeta in Directory.GetDirectories(raizBlog).OrderBy(x => x))
            {
                var pagina = Path.Combine(carpeta, "index.html");
                if (!File.Exists(pagina)) continue;
                sb.AppendLine("  <url>");
                sb.AppendLine($"    <loc>{baseUrl}/blog/{Uri.EscapeDataString(Path.GetFileName(carpeta))}/</loc>");
                sb.AppendLine($"    <lastmod>{File.GetLastWriteTimeUtc(pagina):yyyy-MM-dd}</lastmod>");
                sb.AppendLine("    <changefreq>monthly</changefreq>");
                sb.AppendLine("    <priority>0.7</priority>");
                sb.AppendLine("  </url>");
            }
        }
    }
    catch { }

    sb.AppendLine("</urlset>");
    return Results.Content(sb.ToString(), "application/xml; charset=utf-8");
}).AllowAnonymous();

// ═══════════════════════════════════════════════════════════════════════
//  El formulario de contacto de la web
//
//  La consulta se GUARDA siempre en el sistema (así no se pierde ninguna) y además se
//  manda un aviso por mail. Si el mail falla —o todavía no se configuró— la consulta
//  queda igual: nunca se pierde por un problema de correo.
// ═══════════════════════════════════════════════════════════════════════
app.MapPost("/web/consulta", async (HttpRequest req, AppDbContext db, IWebHostEnvironment env) =>
{
  try
  {
    var f = await req.ReadFormAsync();
    string Campo(string n, int tope) => ((string?)f[n] ?? "").Trim() is var v && v.Length > tope
        ? v.Substring(0, tope) : ((string?)f[n] ?? "").Trim();

    // Trampa para robots: es un campo escondido que una persona nunca ve ni completa.
    // Si viene lleno, es spam: se contesta que salió bien y no se guarda nada.
    if (!string.IsNullOrWhiteSpace((string?)f["apellido2"]))
        return Results.Json(new { ok = true });

    var nombre = Campo("nombre", 160);
    var mensaje = Campo("mensaje", 4000);
    if (nombre.Length < 2 || mensaje.Length < 5)
        return Results.Json(new { ok = false, error = "Faltan el nombre o el mensaje." });

    var email = Campo("email", 160);
    var tipo = Campo("tipo", 20) == "Agencia" ? "Agencia" : "Viajero";

    var consulta = new Wamani.Reservas.Models.ConsultaWeb
    {
        Nombre = nombre,
        Email = string.IsNullOrWhiteSpace(email) ? null : email,
        Telefono = Campo("telefono", 60) is var t && t.Length > 0 ? t : null,
        Tipo = tipo,
        Mensaje = mensaje,
        Origen = Campo("origen", 60) is var o && o.Length > 0 ? o : null,
        CreadaEl = Wamani.Reservas.Services.Reloj.AhoraJujuy()
    };

    try
    {
        db.ConsultasWeb.Add(consulta);
        await db.SaveChangesAsync();
    }
    catch (Exception ex)
    {
        // Si no se puede guardar, se deja escrito en los registros de Render y se le avisa
        // a quien consultó, en vez de mostrarle una pantalla de error.
        Console.WriteLine("[consulta] NO se pudo guardar: " + ex.GetBaseException().Message);
        return Results.Json(new { ok = false, error = "No se pudo guardar la consulta." });
    }

    // El aviso por mail va después de guardar, y si falla no se le avisa a quien consultó:
    // su mensaje ya está a salvo.
    var cuerpo =
        (tipo == "Agencia" ? "CONSULTA DE UNA AGENCIA" : "Consulta de un viajero") + "\n\n" +
        "Nombre: " + consulta.Nombre + "\n" +
        "Mail: " + (consulta.Email ?? "-") + "\n" +
        "Teléfono: " + (consulta.Telefono ?? "-") + "\n" +
        "Vino de: " + (consulta.Origen ?? "la web") + "\n\n" +
        "Mensaje:\n" + consulta.Mensaje + "\n\n" +
        "— Se puede responder directamente a este mail.";

    // Si la persona subió un archivo (por ejemplo, una agencia con su propuesta en PDF):
    // queda GUARDADO en el sistema —se baja después desde la pantalla de Consultas— y
    // además va pegado al mail de aviso, para tenerlo a mano sin entrar al panel.
    (string, byte[], string?)? adjunto = null;
    var archivo = f.Files["archivo"];
    if (archivo is not null && archivo.Length > 0)
    {
        const long TOPE = 10 * 1024 * 1024; // 10 MB: Gmail no acepta mucho más
        var ext = System.IO.Path.GetExtension(archivo.FileName ?? "").ToLowerInvariant();
        // Lista de lo que SÍ se acepta: nada que se pueda ejecutar
        var permitidas = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
                                 ".jpg", ".jpeg", ".png", ".webp", ".txt", ".csv", ".zip" };

        if (archivo.Length > TOPE)
            cuerpo += "\n\n⚠️ Adjuntó un archivo de " + (archivo.Length / 1024 / 1024) +
                      " MB y no entró (el tope son 10 MB). Conviene pedírselo.";
        else if (!permitidas.Contains(ext))
            cuerpo += "\n\n⚠️ Intentó adjuntar un archivo \"" + ext + "\", que no se acepta.";
        else
        {
            using var ms = new MemoryStream();
            await archivo.CopyToAsync(ms);
            var datos = ms.ToArray();
            var limpio = System.IO.Path.GetFileName(archivo.FileName ?? "adjunto");
            adjunto = (limpio, datos, archivo.ContentType);

            // Guardarlo en el disco. El nombre lo pone el sistema (el Id de la consulta
            // más la extensión): así dos archivos que se llamen igual no se pisan y el
            // nombre que escribió la persona nunca toca el disco.
            // Si esto falla, la consulta y el mail salen igual: no se pierde nada.
            try
            {
                var guardado = consulta.Id + ext;
                await System.IO.File.WriteAllBytesAsync(
                    System.IO.Path.Combine(Wamani.Reservas.Services.AdjuntosConsulta.Carpeta(env), guardado), datos);
                consulta.ArchivoNombre = limpio.Length > 260 ? limpio.Substring(0, 260) : limpio;
                consulta.ArchivoGuardado = guardado;
                await db.SaveChangesAsync();
                cuerpo += "\n\n📎 Adjuntó el archivo: " + limpio + " (también queda guardado en el sistema).";
            }
            catch (Exception ex)
            {
                Console.WriteLine("[consulta] no se pudo guardar el adjunto: " + ex.GetBaseException().Message);
                cuerpo += "\n\n📎 Adjuntó el archivo: " + limpio +
                          " (no se pudo guardar en el sistema, así que está SÓLO en este mail).";
            }
        }
    }

    await Wamani.Reservas.Services.Correo.EnviarAsync(
        (tipo == "Agencia" ? "🤝 Consulta de agencia — " : "🎒 Consulta web — ") + consulta.Nombre,
        cuerpo, consulta.Email, adjunto);

    return Results.Json(new { ok = true });
  }
  catch (Exception ex)
  {
    // Pase lo que pase, al visitante NUNCA se le muestra una pantalla de error: se le dice
    // que escriba por WhatsApp. El motivo queda escrito en los registros de Render.
    Console.WriteLine("[consulta] FALLO: " + ex.GetBaseException().Message);
    return Results.Json(new { ok = false, error = "No se pudo enviar la consulta." });
  }
}).AllowAnonymous().DisableAntiforgery();

// ═══════════════════════════════════════════════════════════════════════
//  CUALQUIER OTRA DIRECCIÓN QUE NO EXISTA
//
//  Antes acá no había nada: el servidor contestaba 404 con el cuerpo VACÍO, o sea una
//  pantalla en blanco. El que llegaba por un enlace viejo o escribía mal la dirección se
//  quedaba sin nada para tocar. Ahora ve la misma página de "esa página no existe" que
//  las fichas de excursión, con la lista de lo que sí hay y el botón al inicio.
//
//  MapFallback es lo ÚLTIMO que se prueba: sólo entra cuando ninguna otra ruta coincidió,
//  así que no toca el panel, ni las fichas, ni los archivos de /blog.
// ═══════════════════════════════════════════════════════════════════════
app.MapFallback((AppDbContext db, HttpContext ctx) =>
{
    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
    return Results.Content(Pagina404Html(db), "text/html; charset=utf-8");
});

app.Run();

// Render entrega la conexión a Postgres como una direccion tipo
// "postgres://usuario:clave@servidor:puerto/basedatos". .NET necesita otro formato,
// así que la traducimos acá. Se pide conexión segura (SSL), como exige Render.
static string ConvertirUrlPostgres(string url)
{
    var uri = new Uri(url);
    var datos = uri.UserInfo.Split(':', 2);
    var usuario = Uri.UnescapeDataString(datos[0]);
    var clave = datos.Length > 1 ? Uri.UnescapeDataString(datos[1]) : "";
    var baseDatos = uri.AbsolutePath.TrimStart('/');
    var puerto = uri.Port > 0 ? uri.Port : 5432;
    return $"Host={uri.Host};Port={puerto};Database={baseDatos};Username={usuario};" +
           $"Password={clave};SSL Mode=Require;Trust Server Certificate=true";
}

// Pasa a "sin zona horaria" cualquier columna de fecha que haya quedado creada
// "con zona horaria" en Postgres. No borra ni pierde datos: Postgres convierte los
// valores existentes. Si no hay ninguna para arreglar, no hace nada.
static void ArreglarFechasPostgres(AppDbContext db)
{
    var conn = db.Database.GetDbConnection();
    if (conn.State != System.Data.ConnectionState.Open) conn.Open();

    var aArreglar = new List<(string Tabla, string Columna)>();
    using (var buscar = conn.CreateCommand())
    {
        buscar.CommandText = @"
            SELECT table_name, column_name
            FROM information_schema.columns
            WHERE table_schema = 'public'
              AND data_type = 'timestamp with time zone';";
        using var reader = buscar.ExecuteReader();
        while (reader.Read())
            aArreglar.Add((reader.GetString(0), reader.GetString(1)));
    }

    foreach (var (tabla, columna) in aArreglar)
    {
        using var alter = conn.CreateCommand();
        alter.CommandText =
            $@"ALTER TABLE ""{tabla}"" ALTER COLUMN ""{columna}"" TYPE timestamp without time zone;";
        alter.ExecuteNonQuery();
    }
}

// Agrega una columna a una tabla SQLite solo si todavía no existe (no borra datos).
static void EnsureSqliteColumn(AppDbContext db, string tabla, string columna, string tipoSql)
{
    var conn = db.Database.GetDbConnection();
    if (conn.State != System.Data.ConnectionState.Open) conn.Open();

    bool existe = false;
    using (var check = conn.CreateCommand())
    {
        check.CommandText = $"PRAGMA table_info({tabla});";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columna, StringComparison.OrdinalIgnoreCase))
            {
                existe = true;
                break;
            }
        }
    }

    if (!existe)
    {
        using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {tabla} ADD COLUMN {columna} {tipoSql};";
        alter.ExecuteNonQuery();
    }
}

// La página de "esa página no existe": la usan la ficha de excursión y el MapFallback.
// Ofrece siempre una salida (las experiencias vivas y el botón al inicio) para que nadie
// quede en una pantalla muerta. Va con noindex: es un 404 de verdad, no una página más.
static string Pagina404Html(AppDbContext db)
{
        var vivas = db.ExcursionesWeb.Where(x => x.Activa && x.Clave != "")
                      .OrderBy(x => x.Orden).Select(x => new { x.Clave, x.Nombre }).ToList();
        var lista = string.Concat(vivas.Select(o =>
            "<a href=\"/excursiones/" + Uri.EscapeDataString(o.Clave) + "\">" + System.Net.WebUtility.HtmlEncode(o.Nombre ?? "") + "</a>"));
        var sinNada = $$"""
<!DOCTYPE html>
<html lang="es-AR"><head><meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<meta name="robots" content="noindex,follow">
<title>Esa página no existe | Wamani Turismo</title>
<link rel="icon" href="/favicon.ico" sizes="any">
<link rel="preload" href="/fonts/wamani-titulo.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="/fonts/wamani-texto-400.woff2" as="font" type="font/woff2" crossorigin>
<style>
*{margin:0;padding:0;box-sizing:border-box}
/* -- Las dos tipografias de la marca, servidas por nosotros. No van por Google
      Fonts: asi no hay dos conexiones extra antes de que se vea una letra.
      Los .woff2 estan recortados: 45 KB las cuatro juntas, contra 48 KB que
      bajaba de Google. NO subir nunca el .ttf crudo (333 KB la de titulos). -- */
@font-face{font-family:"Wamani Titulo";src:url("/fonts/wamani-titulo.woff2") format("woff2");
  font-weight:400;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-300.woff2") format("woff2");
  font-weight:300;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-400.woff2") format("woff2");
  font-weight:400;font-style:normal;font-display:swap}
@font-face{font-family:"Wamani Texto";src:url("/fonts/wamani-texto-700.woff2") format("woff2");
  font-weight:700;font-style:normal;font-display:swap}
/* HighVoltage Rough se dibuja un 30% mas ancha de lo que es la marca: SIEMPRE
   condensada al 75% (scaleX .75) y SIEMPRE en mayusculas. Debajo de ~40px se
   empasta, por eso solo la usan los titulos grandes; de ahi para abajo manda
   Moche Bold. Nunca una barra "/" en un titulo: esta fuente la dibuja como un
   garabato (usar "." o "y"). */
body{background:#131c18;color:#ece5d4;font-family:"Wamani Texto",system-ui,-apple-system,"Segoe UI",sans-serif;line-height:1.7;
  min-height:100vh;display:flex;align-items:center;justify-content:center;padding:40px 24px}
.caja{max-width:620px;text-align:center}
h1{font-family:"Wamani Titulo",Impact,"Arial Narrow",sans-serif;font-weight:400;font-size:2.7rem;color:#d8c096;margin-bottom:14px;
  text-transform:uppercase;letter-spacing:.005em;line-height:1.22;
  transform:scaleX(.75)}
p{color:rgba(236,229,212,.72);margin-bottom:28px}
.lista{display:flex;flex-wrap:wrap;gap:10px;justify-content:center;margin-bottom:32px}
.lista a{color:#ece5d4;text-decoration:none;font-size:14.5px;font-weight:600;
  border:1px solid rgba(216,192,150,.25);border-radius:999px;padding:9px 17px;
  transition:border-color .2s,color .2s}
.lista a:hover{border-color:#d8c096;color:#d8c096}
.btn{display:inline-block;background:#d2673a;color:#fff;text-decoration:none;font-weight:700;
  padding:15px 32px;border-radius:999px}
/* La barra de volver también acá: sin ella, el que caía en esta página por un enlace
   viejo no tenía de dónde agarrarse arriba. Era el único lugar del sitio sin salida. */
.barra{position:fixed;top:0;left:0;right:0;padding:18px 22px;background:#131c18;
  border-bottom:1px solid rgba(216,192,150,.18);text-align:left}
.barra a{color:#d8c096;text-decoration:none;font-weight:600;font-size:.95rem}
</style></head>
<body>
<nav class="barra"><a href="/#experiencias">← Volver a todas las experiencias</a></nav>
<div class="caja">
  <h1>Esa página no existe</h1>
  <p>Puede que el enlace esté viejo o que la experiencia ya no esté publicada.
     Estas son las que sí podés hacer con nosotros hoy:</p>
  <div class="lista">{{lista}}</div>
  <a class="btn" href="/">Ir al inicio</a>
</div></body></html>
""";
    return sinNada;
}
