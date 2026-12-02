using System;
using System.Globalization;
using System.Web.Services;
using log4net;

namespace SEJudicialesWS
{
    /// <summary>
    /// Web Service para la consulta de cuentas judiciales.
    /// Saldos, Movimientos, Estados. Los datos salen del API de P1.
    /// </summary>
    [WebService(Namespace = "http://tempuri.org/")]
    [WebServiceBinding(ConformsTo = WsiProfiles.BasicProfile1_1)]
    [System.ComponentModel.ToolboxItem(false)]
    public class ConsultaDeCuentas : WebService
    {
        private static readonly ILog Log = LogManager.GetLogger("ConsultaDeCuentas");

        [WebMethod]
        public string SaldoCuenta(long sucursal, long tipo, long cuenta)
        {
            if (sucursal < 0) return null;
            if (tipo < 0) return null;
            if (cuenta < 0) return null;

            return CoreP1Client.SaldoCuentaXml(sucursal, tipo, cuenta);
        }

        [WebMethod]
        public string PlazoFijoCuenta(long sucursal, long tipo, long cuenta)
        {
            if (sucursal < 0) return null;
            if (tipo < 0) return null;
            if (cuenta < 0) return null;

            return CoreP1Client.PlazoFijoXml(sucursal, tipo, cuenta);
        }

        [WebMethod]
        public string SaldoCuentaPorExpediente(long expediente, long anio, long juzgado, long cuij)
        {
            Log.InfoFormat("SaldoCuentaPorExpediente(expediente: {0}, anio: {1}, juzgado: {2}, cuij: {3})", expediente, anio, juzgado, cuij);

            if (cuij < 0)
            {
                if (expediente < 0) return null;
                if (anio < 0) return null;
                if (juzgado < 0) return null;
            }

            return CoreP1Client.SaldoPorExpedienteXml(expediente, anio, juzgado, cuij);
        }

        [WebMethod]
        public string ObtenerMovHistCuentaPorExpediente(long expediente, long anio, long juzgado, long fechaDesde, long fechaHasta, long cuij)
        {
            Log.InfoFormat("ObtenerMovHistCuentaPorExpediente(expediente: {0}, anio: {1}, juzgado: {2}, fechaDesde: {3}, fechaHasta: {4}, cuij: {5})", expediente, anio, juzgado, fechaDesde, fechaHasta, cuij);

            if (cuij < 0)
            {
                if (expediente < 0) return null;
                if (anio < 0) return null;
                if (juzgado < 0) return null;
            }

            return CoreP1Client.MovimientosPorExpedienteXml(expediente, anio, juzgado, fechaDesde, fechaHasta, cuij);
        }

        [WebMethod]
        public string ObtenerCuentasPorExpediente(long expediente, long anio, long juzgado, long cuij)
        {
            Log.InfoFormat("ObtenerCuentasPorExpediente(expediente: {0}, anio: {1}, juzgado: {2}, cuij: {3})", expediente, anio, juzgado, cuij);

            if (cuij <= 0)
            {
                if (expediente <= 0) return null;
                if (anio <= 0) return null;
                if (juzgado <= 0) return null;
            }
            else
            {
                juzgado = 0;
                expediente = 0;
                anio = 0;
            }

            Log.InfoFormat("CuentasByExpediente(expediente: {0}, anio: {1}, juzgado: {2}, cuij: {3})", expediente, anio, juzgado, cuij);
            return CoreP1Client.CuentasPorExpedienteXml(expediente, anio, juzgado, cuij);
        }

        [WebMethod]
        public string ObtenerMovimientosHistoricosCuenta(long sucursal, long tipo, long cuenta, long fechaDesde, long fechaHasta)
        {
            Log.InfoFormat("ObtenerMovimientosHistoricosCuenta(sucursal: {0}, tipo: {1}, cuenta: {2}, fechaDesde: {3}, fechaHasta: {4})", sucursal, tipo, cuenta, fechaDesde, fechaHasta);

            if (sucursal < 0) return null;
            if (tipo < 0) return null;
            if (cuenta < 0) return null;

            try
            {
                var nfo = new CultureInfo("en-US");
                if (fechaDesde > 0)
                    DateTime.ParseExact(fechaDesde.ToString(), "yyyyMMdd", nfo);

                if (fechaHasta > 0)
                    DateTime.ParseExact(fechaHasta.ToString(), "yyyyMMdd", nfo);
            }
            catch (Exception exc)
            {
                throw new Exception("El formato de fecha debe ser del tipo yyyyMMdd", exc);
            }

            return CoreP1Client.MovimientosXml(sucursal, tipo, cuenta, fechaDesde, fechaHasta);
        }
    }
}
