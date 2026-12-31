using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services
{
    // ======================================================================
    //  LA HUELLA: QUE DECIA LA FILA CUANDO SE DIBUJO LA PANTALLA
    // ======================================================================
    //
    //  EL PROBLEMA QUE RESUELVE, en criollo:
    //
    //  El operativo y los costos se guardan ENTEROS: el formulario manda las
    //  veinte filas juntas, tocaras una o ninguna. Entonces, si Lautaro abre la
    //  pantalla a las 10:00, Canuto la abre a las 10:01 y guarda a las 10:02 un
    //  precio de la fila 5, cuando Lautaro guarda a las 10:03 su cambio de la
    //  fila 12 esta mandando TAMBIEN la fila 5 como la vio a las 10:00. El
    //  cambio de Canuto se borra sin que nadie se entere.
    //
    //  LA SOLUCION: cada fila viaja con la huella de lo que decia cuando se
    //  dibujo. Al guardar se comparan tres cosas, campo por campo:
    //
    //    lo que decia cuando abri  (la huella que viajo en el formulario)
    //    lo que dice ahora la base (lo que pudo haber guardado el otro)
    //    lo que estoy mandando     (lo que hay en la pantalla)
    //
    //  Si lo que mando es IGUAL a la huella, ese campo no lo toque: se deja lo
    //  que haya en la base, que es el trabajo del otro. Si es DISTINTO, lo
    //  cambie yo y se guarda. Asi los dos cambios entran: el de Canuto en la
    //  fila 5 y el mio en la fila 12.
    //
    //  Si los dos tocamos EL MISMO campo de la MISMA fila, gana el ultimo que
    //  guarda —no hay forma de adivinar cual vale—, pero el sistema lo cuenta y
    //  lo avisa en pantalla con nombre y apellido, en vez de callarselo.
    // ======================================================================
    public static class Huella
    {
        // El separador va escapado para que una nota con una barra no corra los
        // campos. Se escapa primero la contrabarra y despues la barra.
        private const char Sep = '|';

        private static string Esc(string? s)
            => (s ?? "").Replace("\\", "\\\\").Replace("|", "\\|");

        public static string Unir(params string?[] campos)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < campos.Length; i++)
            {
                if (i > 0) sb.Append(Sep);
                sb.Append(Esc(campos[i]));
            }
            return sb.ToString();
        }

        public static string[] Separar(string? huella, int cuantos)
        {
            var salida = new List<string>();
            var actual = new StringBuilder();
            var esc = false;
            foreach (var c in huella ?? "")
            {
                if (esc) { actual.Append(c); esc = false; }
                else if (c == '\\') esc = true;
                else if (c == Sep) { salida.Add(actual.ToString()); actual.Clear(); }
                else actual.Append(c);
            }
            salida.Add(actual.ToString());
            // Si llego corta o de mas, se empareja: nunca tira excepcion.
            while (salida.Count < cuantos) salida.Add("");
            return salida.GetRange(0, cuantos).ToArray();
        }

        // ---------- COMO SE ESCRIBE CADA TIPO DE CAMPO ----------
        //
        // Tiene que dar EXACTAMENTE lo mismo que manda el navegador, o cada
        // campo parece cambiado siempre y volvemos al problema de antes.
        public static string N(decimal d) => Pages.Travesias.TravBase.Num(d);
        public static string N(int i) => i.ToString(CultureInfo.InvariantCulture);
        public static string S(bool b) => b ? "1" : "0";
        public static string F(DateTime? f) => f?.ToString("yyyy-MM-dd") ?? "";
        public static string T(string? s) => s ?? "";

        // ---------- LAS DOS PANTALLAS QUE SE GUARDAN ENTERAS ----------

        // El operativo de una salida: los doce campos que se pueden tocar.
        public const int CamposGasto = 12;
        public static string De(TravGasto g) => Unir(
            N(g.Precio), N(g.Cuantos), N(g.Dias), N(g.Liberados),
            T(g.Paga), S(g.FueraDelReparto),
            N(g.Sena), N(g.Saldo), F(g.FechaSena), F(g.FechaSaldo),
            S(g.Pagado), T(g.Nota));

        // El molde de costos de una travesia: los ocho campos que se pueden tocar.
        public const int CamposCosto = 8;
        public static string De(TravCosto c) => Unir(
            T(c.Nombre), T(c.Grupo), T(c.Base),
            N(c.Precio), N(c.Cuantos), N(c.Dias), N(c.Liberados), T(c.Nota));

        // Los pasajeros de las reservas: cuatro datos por persona.
        public const int CamposPasajero = 4;
        public static string De(TravPasajero p) => Unir(
            T(p.NombreCompleto), T(p.Dni), F(p.FechaNacimiento), T(p.Telefono));

        // ---------- LA DECISION, CAMPO POR CAMPO ----------
        //
        // Devuelve true cuando este campo lo cambio quien esta guardando y hay
        // que escribirlo. Si lo mandado es igual a la huella, no lo toco: queda
        // lo que haya en la base.
        public static bool Cambio(string? enviado, string? huella)
            => !string.Equals((enviado ?? "").Trim(), (huella ?? "").Trim(), StringComparison.Ordinal);

        // Y esto es un choque: lo cambie yo Y mientras tanto lo cambio el otro.
        public static bool Choca(string? enviado, string? huella, string? enBase)
            => Cambio(enviado, huella) && Cambio(enBase, huella);
    }
}
