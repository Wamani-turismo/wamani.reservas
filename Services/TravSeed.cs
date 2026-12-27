using System;
using System.Linq;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services
{
    // Deja cargadas las TRES travesias con Canuto, sus costos y las fechas
    // oficiales 2027.
    //
    // Corre una sola vez. Si ya hay travesias no toca nada, asi que un precio
    // corregido a mano no se vuelve a pisar en el proximo deploy. Lo unico que
    // si corre siempre es Modernizar(), que pasa las filas viejas al modelo nuevo.
    public static class TravSeed
    {
        public static void Sembrar(AppDbContext db)
        {
            Modernizar(db);
            PasarAGrupoPorDia(db);
            LimpiarAvisos(db);
            PonerLugares(db);
            GuiasALaRegla(db);
            if (db.TravTravesias.Any()) return;

            // ---------------- IRUYA - NAZARENO ----------------
            var iruya = new TravTravesia
            {
                Nombre = "Iruya – Nazareno",
                Detalle = "5 días · pueblos y cordones de altura",
                Dias = 5, Precio = 1_100_000m, Cupos = 20, Minimo = 6, Guias = 2, Orden = 1,
                Lugares = LugaresIruya
            };
            db.TravTravesias.Add(iruya); db.SaveChanges();

            var o = 0;
            void Fila(int tid, string nombre, string grupo, string bas, decimal precio,
                      int cuantos = 1, int dias = 1, string? nota = null)
                => db.TravCostos.Add(new TravCosto
                {
                    TravesiaId = tid, Nombre = nombre, Base = bas,
                    // El rubro que se escribe aca abajo es solo para leer el seed:
                    // lo que se guarda es el DIA, que sale del nombre.
                    Grupo = GrupoDia.Modernizar(grupo, nombre, bas),
                    Precio = precio, Cuantos = cuantos, Dias = dias,
                    Nota = nota, Orden = ++o
                });

            // Una comida o una noche se cargan en DOS filas: la de los pasajeros y
            // la de los guias. Se ve cuanto sale cada cosa y, sobre todo, se puede
            // liberar al guia justo donde lo liberaron.
            void Par(int tid, string nombre, string grupo, decimal precio, string? nota = null)
            {
                Fila(tid, nombre, grupo, BaseCosto.Pax, precio, nota: nota);
                Fila(tid, nombre + " · guías", grupo, BaseCosto.Guia, precio, nota: nota);
            }

            Par(iruya.Id, "Día 1 · Cena de bienvenida (Iruya)", "Comidas", 20_000m);
            Par(iruya.Id, "Día 2 · Desayuno (Iruya)",           "Comidas",  5_000m);
            Par(iruya.Id, "Día 2 · Almuerzo en marcha",         "Comidas", 15_000m);
            Par(iruya.Id, "Día 3 · Almuerzo en marcha",         "Comidas", 15_000m);
            Par(iruya.Id, "Día 4 · Almuerzo en marcha",         "Comidas", 15_000m);
            Par(iruya.Id, "Día 5 · Almuerzo en marcha",         "Comidas", 15_000m);
            Par(iruya.Id, "Snacks",                             "Comidas", 20_000m);

            Par(iruya.Id, "Hospedaje Chiyayoc",       "Hospedajes", 30_000m, nota: "incluye cena y desayuno");
            Par(iruya.Id, "Hospedaje Rodeo Colorado", "Hospedajes", 70_000m, nota: "incluye cena y desayuno");
            Par(iruya.Id, "Hospedaje Cuesta Azul",    "Hospedajes", 42_000m, nota: "incluye cena y desayuno");

            // El pasaje es un micro: lo paga cada uno, los guias tambien.
            Par(iruya.Id, "Pasaje Grulla · Humahuaca–Iruya", "Traslados", 9_500m);

            // Los vehiculos se alquilan enteros: se paga la unidad, vaya la gente
            // que vaya. Si hace falta otra, se pone 2 y listo.
            Fila(iruya.Id, "Camioneta en Rodeo Colorado", "Traslados", BaseCosto.Fijo, 50_000m,
                 cuantos: 1, nota: "por camioneta alquilada");
            Fila(iruya.Id, "Traffic Nazareno – San Salvador", "Traslados", BaseCosto.Fijo, 750_000m,
                 cuantos: 1, nota: "por traffic alquilada");

            // Lo que se paga por jornada
            Fila(iruya.Id, "Sueldo de los guías", "Equipo", BaseCosto.Guia, 100_000m, dias: 5,
                 nota: "por guía y por día");
            Fila(iruya.Id, "Arriero", "Equipo", BaseCosto.Fijo, 35_000m, cuantos: 1, dias: 4,
                 nota: "por arriero y por día");
            Fila(iruya.Id, "Mulas",   "Equipo", BaseCosto.Fijo, 35_000m, cuantos: 4, dias: 4,
                 nota: "por mula y por día");

            // ---------------- TILCARA - CALILEGUA ----------------
            var tilcara = new TravTravesia
            {
                Nombre = "Tilcara – Calilegua",
                Detalle = "5 días · de la Quebrada a las Yungas",
                Dias = 5, Precio = 1_100_000m, Cupos = 20, Minimo = 4, Guias = 2, Orden = 2
            };
            db.TravTravesias.Add(tilcara); db.SaveChanges();

            o = 0;
            Par(tilcara.Id, "Hospedaje Tilcara",    "Hospedajes", 0m);
            Par(tilcara.Id, "Hospedaje Yuto Pampa", "Hospedajes", 0m);
            Par(tilcara.Id, "Hospedaje Molulo",     "Hospedajes", 0m);
            Par(tilcara.Id, "Hospedaje San Lucas",  "Hospedajes", 0m);
            Fila(tilcara.Id, "Traslado 1", "Traslados", BaseCosto.Fijo, 0m, cuantos: 1);
            Fila(tilcara.Id, "Traslado 2", "Traslados", BaseCosto.Fijo, 0m, cuantos: 1);
            Fila(tilcara.Id, "Traslado 3", "Traslados", BaseCosto.Fijo, 0m, cuantos: 1);
            Fila(tilcara.Id, "Sueldo de los guías", "Equipo", BaseCosto.Guia, 100_000m, dias: 5,
                 nota: "por guía y por día");
            Fila(tilcara.Id, "Arriero", "Equipo", BaseCosto.Fijo, 35_000m, cuantos: 1, dias: 4,
                 nota: "por arriero y por día");
            Fila(tilcara.Id, "Mulas",   "Equipo", BaseCosto.Fijo, 35_000m, cuantos: 4, dias: 4,
                 nota: "por mula y por día");

            // ---------------- ALTO CALILEGUA ----------------
            // Vacia a proposito: todavia no estan los costos.
            var alto = new TravTravesia
            {
                Nombre = "Alto Calilegua",
                Detalle = "5 días · selva de montaña",
                Dias = 5, Precio = 0m, Cupos = 20, Minimo = 4, Guias = 2, Orden = 3
            };
            db.TravTravesias.Add(alto);
            db.SaveChanges();

            // ---------------- LAS FECHAS OFICIALES 2027 ----------------
            void F(int travesiaId, int mes, int dia)
                => db.TravFechas.Add(new TravFecha
                {
                    TravesiaId = travesiaId, Fecha = new DateTime(2027, mes, dia),
                    Cupos = 20, Guias = 2
                });

            F(iruya.Id,   5,  1);   // 1 › 5 may
            F(tilcara.Id, 5, 21);   // 21 › 25 may
            F(alto.Id,    6, 13);   // 13 › 17 jun
            F(iruya.Id,   6, 20);   // 20 › 24 jun
            F(tilcara.Id, 7,  9);   // 9 › 13 jul
            F(iruya.Id,   7, 20);   // 20 › 24 jul
            F(alto.Id,    8, 15);   // 15 › 19 ago
            F(iruya.Id,   9, 16);   // 16 › 20 sep
            F(tilcara.Id,10,  7);   // 7 › 11 oct

            db.SaveChanges();
        }

        // Saca los avisos de "a confirmar" que se sembraron al principio. Lautaro
        // los pidio afuera: los precios los pone el, fila por fila, y un cartel
        // amarillo al lado de cada uno no ayuda en nada.
        private static void LimpiarAvisos(AppDbContext db)
        {
            var c = db.TravCostos.Where(x => x.AConfirmar != null).ToList();
            var g = db.TravGastos.Where(x => x.AConfirmar != null).ToList();
            if (c.Count == 0 && g.Count == 0) return;
            foreach (var x in c) x.AConfirmar = null;
            foreach (var x in g) x.AConfirmar = null;
            db.SaveChanges();
        }

        // Pasa las filas del modelo viejo al nuevo.
        //
        // Antes una sola fila decia "Pasajeros y guías" y mezclaba las dos cosas, y
        // los guias liberados eran dos tildes. Ahora cada comida y cada noche son
        // dos filas (la de los pasajeros y la de los guias) y los liberados son un
        // numero. Esto parte las filas viejas en dos sin perder nada.
        // LOS GRUPOS PASAN A SER LOS DIAS. Corre una sola vez: solo toca las
        // filas que todavia tienen un rubro viejo (Comidas, Traslados...). El dia
        // sale del nombre, que ya viene escrito "Día 2 · Almuerzo en marcha"; lo
        // que no tiene dia queda en "Sin día asignado" para elegirlo a mano.
        // El lugar de cada dia de Iruya-Nazareno, que es el que ya esta cerrado.
        // Las otras dos travesias las carga Lautaro desde la pantalla de costos.
        private const string LugaresIruya = "Iruya, Chiyayoc, Rodeo Colorado, Cuesta Azul, Nazareno";

        // Le pone el lugar a cada dia de Iruya si todavia no lo tiene. Si Lautaro
        // ya escribio algo, no se toca.
        private static void PonerLugares(AppDbContext db)
        {
            var t = db.TravTravesias.FirstOrDefault(x => x.Nombre.Contains("Iruya"));
            if (t == null || !string.IsNullOrWhiteSpace(t.Lugares)) return;
            t.Lugares = LugaresIruya;
            db.SaveChanges();
        }

        private static readonly string[] RubrosViejos =
            { "Comidas", "Hospedajes", "Traslados", "Equipo", "Gastos", "Otros", "Seguros" };

        private static void PasarAGrupoPorDia(AppDbContext db)
        {
            var costos = db.TravCostos.Where(c => RubrosViejos.Contains(c.Grupo)).ToList();
            foreach (var c in costos) c.Grupo = GrupoDia.Modernizar(c.Grupo, c.Nombre, c.Base);

            var gastos = db.TravGastos.Where(g => RubrosViejos.Contains(g.Grupo)).ToList();
            foreach (var g in gastos) g.Grupo = GrupoDia.Modernizar(g.Grupo, g.Nombre, g.Base);

            if (costos.Count > 0 || gastos.Count > 0) db.SaveChanges();
        }

        // LOS GUIAS DE UNA SALIDA SIN GENTE LOS PONE LA REGLA.
        //
        // Seis de las nueve salidas de 2027 quedaron con el tilde de "a mano" y 2
        // guias cargados, con CERO pasajeros: eso inflaba el costo en $781.500 por
        // salida y hacia que dos fechas de la misma travesia costaran distinto.
        // Mientras no haya una sola persona anotada no hay nada que decidir a mano,
        // asi que vuelven a la regla (uno cada 6, minimo 1). En cuanto la salida
        // tiene gente, lo que se puso a mano se respeta y esto no la toca.
        private static void GuiasALaRegla(AppDbContext db)
        {
            var conGente = db.TravReservas.Select(r => r.FechaId).Distinct().ToList();
            var sueltas = db.TravFechas.Where(f => f.GuiasManual && !conGente.Contains(f.Id)).ToList();
            if (sueltas.Count == 0) return;
            foreach (var f in sueltas) { f.GuiasManual = false; f.Guias = 1; }
            db.SaveChanges();
        }

        private static void Modernizar(AppDbContext db)
        {
            var viejas = db.TravCostos.Where(c => c.Base == "Pasajeros y guías"
                                               || c.Base == "Sólo guías"
                                               || c.Base == "Vehículos"
                                               || c.Base == "Equipo").ToList();
            if (viejas.Count == 0) return;

            foreach (var c in viejas)
            {
                if (c.Base == "Pasajeros y guías")
                {
                    // la de los guias va justo debajo
                    db.TravCostos.Add(new TravCosto
                    {
                        TravesiaId = c.TravesiaId, Nombre = c.Nombre + " · guías",
                        Grupo = c.Grupo, Base = BaseCosto.Guia, Precio = c.Precio,
                        Cuantos = 1, Dias = c.Dias, Nota = c.Nota,
                        Orden = c.Orden * 10 + 1
                    });
                    c.Orden = c.Orden * 10;
                    c.Base = BaseCosto.Pax;
                }
                else
                {
                    // El sueldo del guia pasa a "Por guía": asi, si va uno solo,
                    // baja solo. Lo demas (vehiculos, arriero, mulas) queda fijo.
                    var esSueldo = c.EsGuia || c.Nombre.StartsWith("Gu", StringComparison.OrdinalIgnoreCase);
                    c.Base = esSueldo ? BaseCosto.Guia : BaseCosto.Fijo;
                    if (esSueldo && c.Nombre.Trim() == "Guías") c.Nombre = "Sueldo de los guías";
                }
            }
            db.SaveChanges();

            // Lo mismo con los operativos ya abiertos
            foreach (var g in db.TravGastos.Where(x => x.Base == "Pasajeros y guías"
                                                    || x.Base == "Sólo guías"
                                                    || x.Base == "Vehículos"
                                                    || x.Base == "Equipo").ToList())
            {
                if (g.Base == "Pasajeros y guías")
                {
                    db.TravGastos.Add(new TravGasto
                    {
                        FechaId = g.FechaId, Nombre = g.Nombre + " · guías", Grupo = g.Grupo,
                        Base = BaseCosto.Guia, Precio = g.Precio, Cuantos = 1, Dias = g.Dias,
                        Nota = g.Nota, Orden = g.Orden * 10 + 1,
                        Liberados = (g.LibreGuia1 ? 1 : 0) + (g.LibreGuia2 ? 1 : 0),
                        Paga = g.Paga, FueraDelReparto = g.FueraDelReparto
                    });
                    g.Orden = g.Orden * 10;
                    g.Base = BaseCosto.Pax;
                }
                else
                {
                    var esSueldo = g.EsGuia || g.Nombre.StartsWith("Gu", StringComparison.OrdinalIgnoreCase);
                    g.Base = esSueldo ? BaseCosto.Guia : BaseCosto.Fijo;
                    if (esSueldo && g.Nombre.Trim() == "Guías") g.Nombre = "Sueldo de los guías";
                }
            }
            db.SaveChanges();
        }
    }
}
