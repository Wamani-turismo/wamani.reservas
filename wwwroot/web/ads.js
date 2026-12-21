/* La medicion de Google Ads.
   Vive en un solo archivo porque el gtag de Analytics esta repetido en seis
   lugares (la ficha de excursion, La Combi, /a-medida/, /links/, /receptivo/ y
   la portada) y una copia por lugar se desincroniza sola a la primera.

   Hace dos cosas:
   1. Le dice al gtag que ademas de Analytics hay una cuenta de Ads.
   2. Cuenta como conversion cualquier clic a WhatsApp de cualquier pagina.

   El escuchador va en el documento entero y no en cada boton: asi cubre los que
   ya estan, los que aparecen al cambiar de idioma y los que se dibujen manana,
   sin tener que acordarse de engancharlos uno por uno. Va en la fase de captura
   (el true del final) para que dispare aunque el enlace se abra en otra pestana.

   El valor de 1 peso no es lo que vale el cliente: es para que Ads pueda ordenar
   las campanas por valor el dia que haya mas de una. */
(function () {
  var CUENTA = 'AW-18648444532';
  var CONVERSION = 'AW-18648444532/Zb44COusz9EdEPTcorxF';

  if (typeof gtag !== 'function') return;
  gtag('config', CUENTA);

  document.addEventListener('click', function (ev) {
    var destino = ev.target && ev.target.closest ? ev.target.closest('a') : null;
    if (!destino || !destino.href || destino.href.indexOf('wa.me') === -1) return;
    try {
      gtag('event', 'conversion', {
        'send_to': CONVERSION,
        'value': 1.0,
        'currency': 'ARS'
      });
    } catch (e) { }
  }, true);
})();
