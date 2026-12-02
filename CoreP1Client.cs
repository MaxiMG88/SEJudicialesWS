using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Xml;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SEJudicialesWS
{
    /// <summary>
    /// Cliente del API unificado. Traduce los DTO de P1 al XML que ya consume el Poder Judicial.
    /// </summary>
    internal static class CoreP1Client
    {
        public static string SaldoCuentaXml(long sucursal, long tipo, long cuenta)
        {
            var clave = Clave(sucursal, tipo, cuenta);
            var detalle = Post<CuentaDetalle>("cuentas/detalle", new
            {
                sucursal = clave.Sucursal,
                tipoProducto = clave.Tipo,
                numeroCuenta = clave.Numero,
                digito = clave.Digito
            }, permitirNoEncontrado: true);

            if (detalle == null)
            {
                return DocumentoVacio("CuentasDS");
            }

            return CuentasXml(new[] { DesdeDetalle(detalle, clave.Tipo) });
        }

        public static string PlazoFijoXml(long sucursal, long tipo, long cuenta)
        {
            var clave = Clave(sucursal, tipo, cuenta);
            var data = Post<PlazosFijosData>("plazos-fijos/consultar", new
            {
                sucursal = clave.Sucursal,
                tipoProducto = clave.Tipo,
                numeroCuenta = clave.Numero,
                digito = clave.Digito
            }, permitirNoEncontrado: false);

            return PlazosXml(data == null ? null : data.Items);
        }

        public static string CuentasPorExpedienteXml(long expediente, long anio, long juzgado, long cuij)
        {
            var cuentas = BuscarTodas(expediente, anio, juzgado, cuij);
            if (cuentas.Count == 0)
            {
                throw new Exception("No se ha encontrado ninguna cuenta");
            }

            return CuentasXml(cuentas);
        }

        public static string SaldoPorExpedienteXml(long expediente, long anio, long juzgado, long cuij)
        {
            var cuentas = BuscarTodas(expediente, anio, juzgado, cuij);
            if (cuentas.Count == 0)
            {
                throw new Exception("La cuenta no se ha encontrado");
            }

            var primera = cuentas[0];
            return SaldoCuentaXml(primera.Sucursal, primera.Tipo, primera.Cuenta);
        }

        public static string MovimientosXml(long sucursal, long tipo, long cuenta, long fechaDesde, long fechaHasta)
        {
            ValidarFechas(fechaDesde, fechaHasta);
            var clave = Clave(sucursal, tipo, cuenta);
            var desde = fechaDesde > 0 ? FechaIso(fechaDesde) : "1900-01-01";
            var hasta = fechaHasta > 0 ? FechaIso(fechaHasta) : "2900-01-01";
            var items = new List<MovimientoItem>();
            var page = 1;
            var totalPages = 0;
            do
            {
                var data = Post<PaginaMovimientos>("movimientos", new
                {
                    sucursal = clave.Sucursal,
                    tipoProducto = clave.Tipo,
                    numeroCuenta = clave.Numero,
                    digito = clave.Digito,
                    modo = "rango",
                    fechaDesde = desde,
                    fechaHasta = hasta,
                    page,
                    pageSize = 200
                }, permitirNoEncontrado: true);

                if (data == null)
                {
                    break;
                }

                if (data.Items != null)
                {
                    items.AddRange(data.Items);
                }

                totalPages = data.TotalPages;
                page++;
            }
            while (page <= totalPages && page <= 10);

            return MovimientosXml(clave, items);
        }

        public static string MovimientosPorExpedienteXml(long expediente, long anio, long juzgado, long fechaDesde, long fechaHasta, long cuij)
        {
            var cuentas = BuscarTodas(expediente, anio, juzgado, cuij);
            if (cuentas.Count == 0)
            {
                throw new Exception("La cuenta no se ha encontrado");
            }

            var primera = cuentas[0];
            return MovimientosXml(primera.Sucursal, primera.Tipo, primera.Cuenta, fechaDesde, fechaHasta);
        }

        private static List<CuentaFila> BuscarTodas(long expediente, long anio, long juzgado, long cuij)
        {
            var filas = new List<CuentaFila>();
            var page = 1;
            var totalPages = 0;
            do
            {
                var data = Post<PaginaCuentas>("cuentas/buscar", new
                {
                    juzgado = juzgado > 0 ? (long?)juzgado : null,
                    expediente = expediente > 0 ? expediente.ToString(CultureInfo.InvariantCulture) : null,
                    anioExpediente = anio > 0 ? (int?)anio : null,
                    cuij = cuij > 0 ? cuij.ToString(CultureInfo.InvariantCulture) : null,
                    page,
                    pageSize = 200
                }, permitirNoEncontrado: false);

                if (data == null || data.Items == null || data.Items.Count == 0)
                {
                    break;
                }

                foreach (var item in data.Items)
                {
                    filas.Add(DesdeResumen(item));
                }

                totalPages = data.TotalPages;
                page++;
            }
            while (page <= totalPages && page <= 10);

            return filas;
        }

        private static T Post<T>(string path, object body, bool permitirNoEncontrado) where T : class
        {
            var baseUrl = ConfigurationManager.AppSettings["CoreApiBaseUrl"];
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                throw new Exception("Falta CoreApiBaseUrl en Web.config.");
            }

            var url = baseUrl.TrimEnd('/') + "/api/v1/core/" + path;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Accept = "application/json";
            request.Timeout = 100000;
            request.Headers["X-Api-Key"] = ConfigurationManager.AppSettings["CoreApiKey"] ?? string.Empty;
            request.Headers["X-Bank-Context"] = ConfigurationManager.AppSettings["CoreApiBankContext"] ?? "BSF";

            var json = JsonConvert.SerializeObject(body);
            var bytes = Encoding.UTF8.GetBytes(json);
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream())
            {
                stream.Write(bytes, 0, bytes.Length);
            }

            HttpWebResponse response;
            try
            {
                response = (HttpWebResponse)request.GetResponse();
            }
            catch (WebException ex)
            {
                response = ex.Response as HttpWebResponse;
                if (response == null)
                {
                    throw new Exception("No se pudo llamar al API de P1.", ex);
                }
            }

            using (response)
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var payload = reader.ReadToEnd();
                if (permitirNoEncontrado && response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new Exception(MensajeError(payload, response.StatusCode));
                }

                var envelope = JsonConvert.DeserializeObject<ApiEnvelope<T>>(payload);
                if (envelope == null || !envelope.Success)
                {
                    throw new Exception(envelope == null ? "Respuesta vacía del API de P1." : envelope.Message);
                }

                return envelope.Data;
            }
        }

        private static string MensajeError(string payload, HttpStatusCode status)
        {
            try
            {
                var token = JObject.Parse(payload);
                var message = token.Value<string>("message");
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
            catch (Exception)
            {
            }

            return "El API de P1 respondió " + (int)status + ".";
        }

        private static ClaveCuenta Clave(long sucursal, long tipo, long cuenta)
        {
            var sucursalInt = AInt(sucursal, "sucursal");
            var numero = AInt(cuenta, "cuenta");
            return new ClaveCuenta(sucursalInt, AInt(tipo, "tipo"), numero, Digito(sucursalInt, numero));
        }

        private static int Digito(int sucursal, int numeroCuenta)
        {
            var pesos = new[] { 3, 1, 7, 9 };
            var clave = sucursal.ToString("D4", CultureInfo.InvariantCulture)
                + numeroCuenta.ToString("D7", CultureInfo.InvariantCulture);
            var suma = 0;
            for (var i = 0; i < clave.Length; i++)
            {
                suma += (clave[i] - '0') * pesos[i % pesos.Length];
            }

            return (10 - (suma % 10)) % 10;
        }

        private static int AInt(long valor, string nombre)
        {
            if (valor > int.MaxValue)
            {
                throw new Exception(nombre + " excede el rango aceptado por el API.");
            }

            return (int)valor;
        }

        private static void ValidarFechas(long fechaDesde, long fechaHasta)
        {
            if (fechaDesde > 0)
            {
                FechaIso(fechaDesde);
            }

            if (fechaHasta > 0)
            {
                FechaIso(fechaHasta);
            }
        }

        private static string FechaIso(long yyyymmdd)
        {
            DateTime fecha;
            if (!DateTime.TryParseExact(yyyymmdd.ToString(CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha))
            {
                throw new Exception("El formato de fecha debe ser del tipo yyyyMMdd");
            }

            return fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string FechaCompacta(string iso)
        {
            DateTime fecha;
            if (string.IsNullOrWhiteSpace(iso) || !DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha))
            {
                return null;
            }

            return fecha.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        private static CuentaFila DesdeDetalle(CuentaDetalle detalle, int tipoPedido)
        {
            return new CuentaFila
            {
                Sucursal = detalle.Sucursal,
                Tipo = detalle.TipoProducto ?? tipoPedido,
                Cuenta = detalle.NumeroCuenta,
                Nombre = Primero(detalle.Denominacion, detalle.NombreTitular, detalle.Caratula),
                Cbu = detalle.Cbu,
                SaldoContable = detalle.SaldoContable,
                SaldoOperativo = detalle.SaldoOperativo ?? detalle.Saldo,
                Expediente = detalle.Expediente,
                Anio = detalle.AnioExpediente,
                Cuij = detalle.Cuij,
                Juzgado = detalle.Juzgado,
                Estado = detalle.Estado
            };
        }

        private static CuentaFila DesdeResumen(CuentaResumen item)
        {
            return new CuentaFila
            {
                Sucursal = item.Sucursal,
                Tipo = item.TipoProducto ?? 0,
                Cuenta = item.NumeroCuenta,
                Nombre = Primero(item.NombreCuenta, item.Caratula),
                Cbu = item.Cbu,
                SaldoContable = item.SaldoContable,
                SaldoOperativo = item.SaldoOperativo ?? item.Saldo,
                Expediente = item.Expediente,
                Anio = item.AnioExpediente,
                Cuij = item.Cuij,
                Juzgado = item.Juzgado,
                Estado = item.Estado
            };
        }

        private static string CuentasXml(IList<CuentaFila> cuentas)
        {
            var buffer = new StringBuilder();
            using (var writer = XmlWriter.Create(buffer, SinDeclaracion()))
            {
                writer.WriteStartElement("CuentasDS");
                foreach (var cuenta in cuentas)
                {
                    writer.WriteStartElement("DJMAESASE");
                    Entero(writer, "SEJSUC", cuenta.Sucursal);
                    Entero(writer, "SEJTIPO", cuenta.Tipo);
                    Entero(writer, "SEJCUENTA", cuenta.Cuenta);
                    Texto(writer, "SEJNOMCTA", cuenta.Nombre);
                    Texto(writer, "SEJCBU", cuenta.Cbu);
                    Decimal(writer, "SEJSDOCONT", cuenta.SaldoContable);
                    Decimal(writer, "SEJSDOOPER", cuenta.SaldoOperativo);
                    EnteroOpcional(writer, "SEJEXPED", cuenta.Expediente);
                    EnteroOpcional(writer, "SEJEXPANIO", cuenta.Anio);
                    Texto(writer, "SEJCUIJ", cuenta.Cuij);
                    EnteroOpcional(writer, "SEJNROCLI1", cuenta.Juzgado);
                    Texto(writer, "SEJDESEST", cuenta.Estado);
                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
            }

            return buffer.ToString();
        }

        private static string PlazosXml(IList<PlazoFijoItem> items)
        {
            var buffer = new StringBuilder();
            using (var writer = XmlWriter.Create(buffer, SinDeclaracion()))
            {
                writer.WriteStartElement("PlazoFijoDS");
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        writer.WriteStartElement("PFCERTIBF");
                        EnteroOpcional(writer, "SUCCERTI", item.SucursalCertificado);
                        EnteroOpcional(writer, "TIPCERTI", item.TipoCertificado);
                        Texto(writer, "NUMCERTI", item.NumeroCertificado);
                        Texto(writer, "FECALTA", FechaCompacta(item.FechaConstitucion));
                        Texto(writer, "FECVTO", FechaCompacta(item.FechaVencimiento));
                        Texto(writer, "FECPAG", FechaCompacta(item.FechaPago));
                        EnteroOpcional(writer, "PLAZOREN", item.PlazoRenovacion);
                        EnteroOpcional(writer, "PLAZO", item.PlazoDias);
                        Decimal(writer, "CAPITAL", item.Capital);
                        Decimal(writer, "AJUSTE", item.Ajuste);
                        Decimal(writer, "INTERES", item.Intereses);
                        Decimal(writer, "RETENCION", item.Retencion);
                        Decimal(writer, "MONTO", item.Monto);
                        Decimal(writer, "TASATNA", item.Tasa);
                        Decimal(writer, "TASATEM", item.TasaEfectiva);
                        writer.WriteEndElement();
                    }
                }

                writer.WriteEndElement();
            }

            return buffer.ToString();
        }

        private static string MovimientosXml(ClaveCuenta clave, IList<MovimientoItem> items)
        {
            var buffer = new StringBuilder();
            using (var writer = XmlWriter.Create(buffer, SinDeclaracion()))
            {
                writer.WriteStartElement("MovHistoricosDS");
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        writer.WriteStartElement("DJHISTOSE");
                        Entero(writer, "HISUC", clave.Sucursal);
                        Entero(writer, "HITIPO", clave.Tipo);
                        Entero(writer, "HICUENTA", clave.Numero);
                        Texto(writer, "HISFECHA", FechaCompacta(item.Fecha));
                        Texto(writer, "CPANOM2", item.Concepto);
                        Decimal(writer, "HIIMPORTE", item.Importe);
                        Texto(writer, "HISSIGNO", string.Equals(item.Tipo, "DEBITO", StringComparison.OrdinalIgnoreCase) ? "-" : "+");
                        Texto(writer, "HICODMOV", item.CodigoMovimiento);
                        Texto(writer, "HICOMPROB", item.Comprobante);
                        Texto(writer, "CPACONTRAS", item.Contrasiento);
                        writer.WriteEndElement();
                    }
                }

                writer.WriteEndElement();
            }

            return buffer.ToString();
        }

        private static string DocumentoVacio(string raiz)
        {
            return "<" + raiz + " />";
        }

        private static XmlWriterSettings SinDeclaracion()
        {
            return new XmlWriterSettings
            {
                OmitXmlDeclaration = true,
                Encoding = Encoding.UTF8,
                ConformanceLevel = ConformanceLevel.Document
            };
        }

        private static void Entero(XmlWriter writer, string nombre, long valor)
        {
            writer.WriteElementString(nombre, valor.ToString(CultureInfo.InvariantCulture));
        }

        private static void EnteroOpcional(XmlWriter writer, string nombre, long? valor)
        {
            if (valor.HasValue)
            {
                Entero(writer, nombre, valor.Value);
            }
        }

        private static void Decimal(XmlWriter writer, string nombre, decimal? valor)
        {
            if (valor.HasValue)
            {
                writer.WriteElementString(nombre, XmlConvert.ToString(valor.Value));
            }
        }

        private static void Texto(XmlWriter writer, string nombre, string valor)
        {
            if (!string.IsNullOrWhiteSpace(valor))
            {
                writer.WriteElementString(nombre, valor.Trim());
            }
        }

        private static string Primero(params string[] valores)
        {
            foreach (var valor in valores)
            {
                if (!string.IsNullOrWhiteSpace(valor))
                {
                    return valor.Trim();
                }
            }

            return null;
        }

        private sealed class ClaveCuenta
        {
            public ClaveCuenta(int sucursal, int tipo, int numero, int digito)
            {
                Sucursal = sucursal;
                Tipo = tipo;
                Numero = numero;
                Digito = digito;
            }

            public int Sucursal { get; private set; }
            public int Tipo { get; private set; }
            public int Numero { get; private set; }
            public int Digito { get; private set; }
        }

        private sealed class CuentaFila
        {
            public int Sucursal { get; set; }
            public int Tipo { get; set; }
            public int Cuenta { get; set; }
            public string Nombre { get; set; }
            public string Cbu { get; set; }
            public decimal? SaldoContable { get; set; }
            public decimal? SaldoOperativo { get; set; }
            public long? Expediente { get; set; }
            public int? Anio { get; set; }
            public string Cuij { get; set; }
            public long? Juzgado { get; set; }
            public string Estado { get; set; }
        }

        private sealed class ApiEnvelope<T>
        {
            [JsonProperty("success")]
            public bool Success { get; set; }

            [JsonProperty("data")]
            public T Data { get; set; }

            [JsonProperty("message")]
            public string Message { get; set; }
        }

        private sealed class PaginaCuentas
        {
            [JsonProperty("totalPages")]
            public int TotalPages { get; set; }

            [JsonProperty("items")]
            public List<CuentaResumen> Items { get; set; }
        }

        private sealed class PaginaMovimientos
        {
            [JsonProperty("totalPages")]
            public int TotalPages { get; set; }

            [JsonProperty("items")]
            public List<MovimientoItem> Items { get; set; }
        }

        private sealed class CuentaResumen
        {
            [JsonProperty("sucursal")]
            public int Sucursal { get; set; }

            [JsonProperty("tipoProducto")]
            public int? TipoProducto { get; set; }

            [JsonProperty("numeroCuenta")]
            public int NumeroCuenta { get; set; }

            [JsonProperty("saldo")]
            public decimal? Saldo { get; set; }

            [JsonProperty("cbu")]
            public string Cbu { get; set; }

            [JsonProperty("caratula")]
            public string Caratula { get; set; }

            [JsonProperty("juzgado")]
            public long? Juzgado { get; set; }

            [JsonProperty("cuij")]
            public string Cuij { get; set; }

            [JsonProperty("estado")]
            public string Estado { get; set; }

            [JsonProperty("expediente")]
            public long? Expediente { get; set; }

            [JsonProperty("anioExpediente")]
            public int? AnioExpediente { get; set; }

            [JsonProperty("nombreCuenta")]
            public string NombreCuenta { get; set; }

            [JsonProperty("saldoContable")]
            public decimal? SaldoContable { get; set; }

            [JsonProperty("saldoOperativo")]
            public decimal? SaldoOperativo { get; set; }
        }

        private sealed class CuentaDetalle
        {
            [JsonProperty("sucursal")]
            public int Sucursal { get; set; }

            [JsonProperty("tipoProducto")]
            public int? TipoProducto { get; set; }

            [JsonProperty("numeroCuenta")]
            public int NumeroCuenta { get; set; }

            [JsonProperty("saldo")]
            public decimal Saldo { get; set; }

            [JsonProperty("saldoContable")]
            public decimal? SaldoContable { get; set; }

            [JsonProperty("saldoOperativo")]
            public decimal? SaldoOperativo { get; set; }

            [JsonProperty("cbu")]
            public string Cbu { get; set; }

            [JsonProperty("estado")]
            public string Estado { get; set; }

            [JsonProperty("denominacion")]
            public string Denominacion { get; set; }

            [JsonProperty("caratula")]
            public string Caratula { get; set; }

            [JsonProperty("juzgado")]
            public long? Juzgado { get; set; }

            [JsonProperty("cuij")]
            public string Cuij { get; set; }

            [JsonProperty("nombreTitular")]
            public string NombreTitular { get; set; }

            [JsonProperty("expediente")]
            public long? Expediente { get; set; }

            [JsonProperty("anioExpediente")]
            public int? AnioExpediente { get; set; }
        }

        private sealed class PlazosFijosData
        {
            [JsonProperty("items")]
            public List<PlazoFijoItem> Items { get; set; }
        }

        private sealed class PlazoFijoItem
        {
            [JsonProperty("numeroCertificado")]
            public string NumeroCertificado { get; set; }

            [JsonProperty("fechaConstitucion")]
            public string FechaConstitucion { get; set; }

            [JsonProperty("fechaVencimiento")]
            public string FechaVencimiento { get; set; }

            [JsonProperty("capital")]
            public decimal? Capital { get; set; }

            [JsonProperty("tasa")]
            public decimal? Tasa { get; set; }

            [JsonProperty("intereses")]
            public decimal? Intereses { get; set; }

            [JsonProperty("sucursalCertificado")]
            public int? SucursalCertificado { get; set; }

            [JsonProperty("tipoCertificado")]
            public int? TipoCertificado { get; set; }

            [JsonProperty("fechaPago")]
            public string FechaPago { get; set; }

            [JsonProperty("plazoDias")]
            public int? PlazoDias { get; set; }

            [JsonProperty("plazoRenovacion")]
            public int? PlazoRenovacion { get; set; }

            [JsonProperty("ajuste")]
            public decimal? Ajuste { get; set; }

            [JsonProperty("retencion")]
            public decimal? Retencion { get; set; }

            [JsonProperty("monto")]
            public decimal? Monto { get; set; }

            [JsonProperty("tasaEfectiva")]
            public decimal? TasaEfectiva { get; set; }
        }

        private sealed class MovimientoItem
        {
            [JsonProperty("comprobante")]
            public string Comprobante { get; set; }

            [JsonProperty("fecha")]
            public string Fecha { get; set; }

            [JsonProperty("concepto")]
            public string Concepto { get; set; }

            [JsonProperty("importe")]
            public decimal Importe { get; set; }

            [JsonProperty("tipo")]
            public string Tipo { get; set; }

            [JsonProperty("codigoMovimiento")]
            public string CodigoMovimiento { get; set; }

            [JsonProperty("contrasiento")]
            public string Contrasiento { get; set; }
        }
    }
}
