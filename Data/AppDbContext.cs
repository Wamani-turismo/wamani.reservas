using Microsoft.EntityFrameworkCore;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Data
{
    // Es la "puerta" a la base de datos. Guarda y trae las reservas y excursiones.
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Reserva> Reservas => Set<Reserva>();
        public DbSet<Excursion> Excursiones => Set<Excursion>();
        public DbSet<GastoExcursion> GastosExcursion => Set<GastoExcursion>();
        public DbSet<EtapaExcursion> EtapasExcursion => Set<EtapaExcursion>();
        public DbSet<OperativoGasto> OperativoGastos => Set<OperativoGasto>();
        public DbSet<OperativoSalida> OperativoSalidas => Set<OperativoSalida>();
        public DbSet<Proveedor> Proveedores => Set<Proveedor>();
        public DbSet<AliasProveedor> AliasProveedores => Set<AliasProveedor>();
        public DbSet<OperativoProveedor> OperativoProveedores => Set<OperativoProveedor>();
        public DbSet<Pasajero> Pasajeros => Set<Pasajero>();
        public DbSet<Interesado> Interesados => Set<Interesado>();
        public DbSet<Usuario> Usuarios => Set<Usuario>();
        public DbSet<GastoEmpresa> GastosEmpresa => Set<GastoEmpresa>();
        public DbSet<IngresoExtra> IngresosExtra => Set<IngresoExtra>();
        public DbSet<Retiro> Retiros => Set<Retiro>();
        public DbSet<Aporte> Aportes => Set<Aporte>();
        public DbSet<MovimientoFondo> MovimientosFondo => Set<MovimientoFondo>();
        public DbSet<ArqueoCaja> ArqueosCaja => Set<ArqueoCaja>();

        // Las fechas ya programadas de La Combi de Wamani (ver Models/SalidaCombi.cs)
        public DbSet<SalidaCombi> SalidasCombi => Set<SalidaCombi>();

        // --- Contenido de la LANDING (página pública), editable desde "🌐 Web" ---
        public DbSet<ContenidoWeb> ContenidoWeb => Set<ContenidoWeb>();
        public DbSet<ExcursionWeb> ExcursionesWeb => Set<ExcursionWeb>();
        public DbSet<TestimonioWeb> TestimoniosWeb => Set<TestimonioWeb>();
        public DbSet<IntegranteWeb> IntegrantesWeb => Set<IntegranteWeb>();
        public DbSet<VideoWeb> VideosWeb => Set<VideoWeb>();

        // Las consultas que deja la gente con el formulario de la web
        public DbSet<ConsultaWeb> ConsultasWeb => Set<ConsultaWeb>();

        // --- TRAVESIAS CON CANUTO TREKKING (ver Models/Travesias.cs) ---
        // Tablas aparte a proposito: esa plata es mitad de Canuto y no puede
        // entrar en la caja, los gastos ni los ingresos extra de Wamani.
        public DbSet<TravTravesia> TravTravesias => Set<TravTravesia>();
        public DbSet<TravCosto> TravCostos => Set<TravCosto>();
        public DbSet<TravFecha> TravFechas => Set<TravFecha>();
        public DbSet<TravReserva> TravReservas => Set<TravReserva>();
        public DbSet<TravPago> TravPagos => Set<TravPago>();
        public DbSet<TravPasajero> TravPasajeros => Set<TravPasajero>();
        public DbSet<TravGasto> TravGastos => Set<TravGasto>();
        public DbSet<TravExtra> TravExtras => Set<TravExtra>();
        public DbSet<TravLiquidacion> TravLiquidaciones => Set<TravLiquidacion>();

        // Quién movió plata en el sistema (ver Services/Registro.cs)
        public DbSet<Actividad> Actividades => Set<Actividad>();

        // --- OBJETIVOS: el tablero de trabajo de los socios (ver Models/Objetivos.cs) ---
        // Organización interna. No toca reservas, caja ni ningún número.
        public DbSet<Sprint> Sprints => Set<Sprint>();
        public DbSet<Tarea> Tareas => Set<Tarea>();
        public DbSet<TareaMovimiento> TareaMovimientos => Set<TareaMovimiento>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // En Postgres (internet) las fechas se guardan SIN zona horaria.
            //
            // Las fechas de este sistema son fechas de agenda: "la excursión sale el 20/07"
            // es el 20/07 en Jujuy, no un momento exacto del planeta. Si no se aclara esto,
            // Postgres las trata como "con zona horaria" y exige que se le manden en horario
            // UTC, lo que rompe todas las consultas que filtran por fecha (Salidas, Operativo)
            // y además podría correr una salida un día para atrás o para adelante.
            //
            // Solo aplica a Postgres: en SQLite (tu compu) no cambia nada.
            if (Database.IsNpgsql())
            {
                foreach (var entidad in modelBuilder.Model.GetEntityTypes())
                    foreach (var propiedad in entidad.GetProperties())
                        if (propiedad.ClrType == typeof(DateTime) || propiedad.ClrType == typeof(DateTime?))
                            propiedad.SetColumnType("timestamp without time zone");
            }
        }
    }
}
