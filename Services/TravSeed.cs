using System;
using System.Linq;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services
{
    // Deja cargadas las TRES travesias con Canuto y sus fechas oficiales 2027.
    //
    // Corre una sola vez: si ya hay travesias cargadas no toca nada, asi que un
    // precio corregido a mano no se vuelve a pisar en el proximo deploy.
    public static class TravSeed
    {
        public static void Sembrar(AppDbContext db)
        {
            if (db.TravTravesias.Any()) return;

            // ---------- IRUYA - NAZARENO ----------
            var iruya = new TravTravesia
            {
                Nombre = "Iruya – Nazareno",
                Detalle = "5 días · pueblos y cordones de altura",
                Dias = 5, Precio = 1_100_000m, Cupos = 20, Minimo = 6, Orden = 1
            };
            db.TravTravesias.Add(iruya); db.SaveChanges();

            int o = 0;
            void C(string nombre, string grupo, string bas, decimal precio,
                   int cuantos = 1, int dias = 1, bool lib = false, bool guia = false,
                   string? nota = null, string? ac = null)
                => db.TravCostos.Add(new TravCosto
                {
                    TravesiaId = iruya.Id, Nombre = nombre, Grupo = grupo, Base = bas,
                    Precio = precio, Cuantos = cuantos, Dias = dias,
                    Liberable = lib, EsGuia = guia, Nota = nota, AConfirmar = ac, Orden = ++o
                });

            C("Dia 1 · Cena de bienvenida (Iruya)", "Comidas", BaseCosto.PaxGuias, 20_000m, lib: true);
            C("Dia 2 · Desayuno (Iruya)",           "Comidas", BaseCosto.PaxGuias,  5_000m, lib: true);
            C("Dia 2 · Almuerzo en marcha",         "Comidas", BaseCosto.PaxGuias, 15_000m, lib: true);
            C("Dia 3 · Almuerzo en marcha",         "Comidas", BaseCosto.PaxGuias, 15_000m, lib: true, ac: "confirmar el precio");
            C("Dia 4 · Almuerzo en marcha",         "Comidas", BaseCosto.PaxGuias, 15_000m, lib: true, ac: "confirmar el precio");
            C("Dia 5 · Almuerzo en marcha",         "Comidas", BaseCosto.PaxGuias, 15_000m, lib: true, ac: "confirmar el precio");
            C("Snacks",                             "Comidas", BaseCosto.PaxGuias, 20_000m);
            C("Hospedaje Chiyayoc",       "Hospedajes", BaseCosto.PaxGuias, 30_000m, lib: true, nota: "incluye cena y desayuno");
            C("Hospedaje Rodeo Colorado", "Hospedajes", BaseCosto.PaxGuias, 70_000m, lib: true, nota: "incluye cena y desayuno");
            C("Hospedaje Cuesta Azul",    "Hospedajes", BaseCosto.PaxGuias, 42_000m, lib: true, nota: "incluye cena y desayuno");
            C("Pasaje Grulla · Humahuaca–Iruya", "Traslados", BaseCosto.PaxGuias, 9_500m);
            C("Camioneta en Rodeo Colorado",     "Traslados", BaseCosto.Vehiculo, 50_000m, cuantos: 1, nota: "una o dos, lo deciden ustedes");
            C("Traffic Nazareno – San Salvador", "Traslados", BaseCosto.Vehiculo, 750_000m, cuantos: 1, nota: "entran todos; se puede sumar otra");
            C("Guías",  "Equipo", BaseCosto.Equipo, 100_000m, cuantos: 2, dias: 5, guia: true);
            C("Arriero", "Equipo", BaseCosto.Equipo,  35_000m, cuantos: 1, dias: 4);
            C("Mulas",   "Equipo", BaseCosto.Equipo,  35_000m, cuantos: 4, dias: 4);

            // ---------- TILCARA - CALILEGUA ----------
            var tilcara = new TravTravesia
            {
                Nombre = "Tilcara – Calilegua",
                Detalle = "5 días · de la Quebrada a las Yungas",
                Dias = 5, Precio = 1_100_000m, Cupos = 20, Minimo = 4, Orden = 2
            };
            db.TravTravesias.Add(tilcara); db.SaveChanges();

            int o2 = 0;
            void T(string nombre, string grupo, string bas, decimal precio,
                   int cuantos = 1, int dias = 1, bool lib = false, bool guia = false, string? ac = null)
                => db.TravCostos.Add(new TravCosto
                {
                    TravesiaId = tilcara.Id, Nombre = nombre, Grupo = grupo, Base = bas,
                    Precio = precio, Cuantos = cuantos, Dias = dias,
                    Liberable = lib, EsGuia = guia, AConfirmar = ac, Orden = ++o2
                });

            T("Hospedaje Tilcara",    "Hospedajes", BaseCosto.PaxGuias, 0m, lib: true, ac: "falta el precio");
            T("Hospedaje Yuto Pampa", "Hospedajes", BaseCosto.PaxGuias, 0m, lib: true, ac: "falta el precio");
            T("Hospedaje Molulo",     "Hospedajes", BaseCosto.PaxGuias, 0m, lib: true, ac: "falta el precio");
            T("Hospedaje San Lucas",  "Hospedajes", BaseCosto.PaxGuias, 0m, lib: true, ac: "falta el precio");
            T("Traslado 1", "Traslados", BaseCosto.Vehiculo, 0m, cuantos: 1, ac: "falta el precio");
            T("Traslado 2", "Traslados", BaseCosto.Vehiculo, 0m, cuantos: 1, ac: "falta el precio");
            T("Traslado 3", "Traslados", BaseCosto.Vehiculo, 0m, cuantos: 1, ac: "falta el precio");
            T("Guías",  "Equipo", BaseCosto.Equipo, 100_000m, cuantos: 2, dias: 5, guia: true);
            T("Arriero", "Equipo", BaseCosto.Equipo,  35_000m, cuantos: 1, dias: 4);
            T("Mulas",   "Equipo", BaseCosto.Equipo,  35_000m, cuantos: 4, dias: 4);

            // ---------- ALTO CALILEGUA ----------
            // Vacia a proposito: todavia no estan los costos.
            var alto = new TravTravesia
            {
                Nombre = "Alto Calilegua",
                Detalle = "5 días · selva de montaña",
                Dias = 5, Precio = 0m, Cupos = 20, Minimo = 4, Orden = 3
            };
            db.TravTravesias.Add(alto);
            db.SaveChanges();

            // ---------- LAS FECHAS OFICIALES 2027 ----------
            void F(int travesiaId, int mes, int dia)
                => db.TravFechas.Add(new TravFecha
                {
                    TravesiaId = travesiaId,
                    Fecha = new DateTime(2027, mes, dia),
                    Cupos = 20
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
    }
}
