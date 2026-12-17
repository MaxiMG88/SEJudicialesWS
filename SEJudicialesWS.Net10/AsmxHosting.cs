using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SoapCore;
using SoapCore.Extensibility;

namespace SEJudicialesWS
{
    public static class AsmxHosting
    {
        public static void AddAsmxFaults(IServiceCollection services)
        {
            services.AddHttpContextAccessor();
            foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IFaultExceptionTransformer)).ToList())
            {
                services.Remove(descriptor);
            }

            services.AddSingleton<IFaultExceptionTransformer, AsmxFaultTransformer>();
        }

        public static void UseStaticMetadata(WebApplication app, string asmxPath, string wsdlFile, string discoFile)
        {
            var wsdl = File.ReadAllText(wsdlFile);
            var disco = File.ReadAllText(discoFile);
            app.Use(async (context, next) =>
            {
                context.Response.OnStarting(() =>
                {
                    if (context.Request.Path.StartsWithSegments(asmxPath))
                    {
                        context.Response.Headers.Remove("SOAPAction");
                    }

                    return Task.CompletedTask;
                });

                if (!HttpMethods.IsGet(context.Request.Method) || !context.Request.Path.StartsWithSegments(asmxPath, out var remaining) || remaining.HasValue)
                {
                    await next();
                    return;
                }

                if (context.Request.Query.ContainsKey("wsdl"))
                {
                    await WriteMetadata(context, wsdl, asmxPath);
                    return;
                }

                if (context.Request.Query.ContainsKey("disco"))
                {
                    await WriteMetadata(context, disco, asmxPath);
                    return;
                }

                await next();
            });
        }

        public static void UseHttpBindings<TService>(WebApplication app, string asmxPath) where TService : class
        {
            app.Use(async (context, next) =>
            {
                if (!context.Request.Path.StartsWithSegments(asmxPath, out var remaining) || !remaining.HasValue)
                {
                    await next();
                    return;
                }

                var operation = remaining.Value.Trim('/');
                if (operation.Length == 0 || operation.IndexOf('/') >= 0)
                {
                    await next();
                    return;
                }

                var isGet = HttpMethods.IsGet(context.Request.Method);
                var isFormPost = HttpMethods.IsPost(context.Request.Method) && context.Request.HasFormContentType;
                if (!isGet && !isFormPost)
                {
                    await next();
                    return;
                }

                var method = typeof(TService).GetMethod(operation, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                if (method == null)
                {
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync("Server did not recognize the HTTP operation " + operation);
                    return;
                }

                try
                {
                    var arguments = await BindArguments(context, method, isGet);
                    var service = context.RequestServices.GetRequiredService<TService>();
                    var result = method.Invoke(service, arguments);
                    await WriteHttpResult(context, method.ReturnType, result);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    await WriteHttpError(context, ex.InnerException);
                }
                catch (Exception ex)
                {
                    await WriteHttpError(context, ex);
                }
            });
        }

        private static async Task<string> WriteMetadata(HttpContext context, string template, string asmxPath)
        {
            var current = context.Request.Scheme + "://" + context.Request.Host + context.Request.PathBase + asmxPath;
            var body = Regex.Replace(template, "https?://[^\"']+" + Regex.Escape(asmxPath), current, RegexOptions.IgnoreCase);
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "text/xml; charset=utf-8";
            await context.Response.WriteAsync(body);
            return body;
        }

        private static async Task<object[]> BindArguments(HttpContext context, MethodInfo method, bool isGet)
        {
            IReadOnlyDictionary<string, string> values;
            if (isGet)
            {
                values = context.Request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var form = await context.Request.ReadFormAsync();
                values = form.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            }

            var parameters = method.GetParameters();
            var arguments = new object[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                string raw;
                if (!values.TryGetValue(parameter.Name, out raw) || raw == null)
                {
                    arguments[i] = parameter.ParameterType == typeof(string) ? null : Activator.CreateInstance(parameter.ParameterType);
                    continue;
                }

                if (parameter.ParameterType == typeof(string))
                {
                    arguments[i] = raw;
                }
                else if (parameter.ParameterType == typeof(long))
                {
                    arguments[i] = long.Parse(raw, CultureInfo.InvariantCulture);
                }
                else
                {
                    arguments[i] = Convert.ChangeType(raw, parameter.ParameterType, CultureInfo.InvariantCulture);
                }
            }

            return arguments;
        }

        private static async Task WriteHttpResult(HttpContext context, Type returnType, object result)
        {
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "text/xml; charset=utf-8";
            if (typeof(XmlNode).IsAssignableFrom(returnType))
            {
                var node = result as XmlNode;
                var element = node as XmlElement ?? (node as XmlDocument)?.DocumentElement;
                var payload = element == null ? string.Empty : element.OuterXml;
                await context.Response.WriteAsync("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" + payload);
                return;
            }

            var text = result as string;
            if (text == null)
            {
                await context.Response.WriteAsync("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<string xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\" xmlns=\"http://tempuri.org/\" />");
                return;
            }

            await context.Response.WriteAsync("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<string xmlns=\"http://tempuri.org/\">" + Escape(text) + "</string>");
        }

        private static async Task WriteHttpError(HttpContext context, Exception exception)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(exception.ToString());
        }

        private static string Escape(string value)
        {
            var buffer = new StringBuilder();
            using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment }))
            {
                writer.WriteString(value);
            }

            return buffer.ToString();
        }
    }

    public sealed class AsmxFaultTransformer : IFaultExceptionTransformer
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public AsmxFaultTransformer(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public Message ProvideFault(Exception exception, MessageVersion messageVersion, Message requestMessage, ConcurrentXmlNamespaceLookup xmlNamespaceLookup)
        {
            var writer = new AsmxFaultBodyWriter(exception, messageVersion, xmlNamespaceLookup, IsLocalRequest());
            var message = Message.CreateMessage(messageVersion, null, writer);
            var custom = new CustomMessage(message);
            typeof(CustomMessage).GetProperty(nameof(CustomMessage.XmlNamespaceLookup)).GetSetMethod(true).Invoke(custom, new object[] { xmlNamespaceLookup });
            return custom;
        }

        private bool IsLocalRequest()
        {
            var address = _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress;
            return address == null || IPAddress.IsLoopback(address);
        }
    }

    internal sealed class AsmxFaultBodyWriter : BodyWriter
    {
        private readonly Exception _exception;
        private readonly MessageVersion _version;
        private readonly ConcurrentXmlNamespaceLookup _lookup;
        private readonly bool _local;

        public AsmxFaultBodyWriter(Exception exception, MessageVersion version, ConcurrentXmlNamespaceLookup lookup, bool local)
            : base(true)
        {
            _exception = exception;
            _version = version;
            _lookup = lookup;
            _local = local;
        }

        protected override void OnWriteBodyContents(XmlDictionaryWriter writer)
        {
            var soap12 = _version.Envelope == EnvelopeVersion.Soap12;
            var envelopeNamespace = soap12
                ? "http://www.w3.org/2003/05/soap-envelope"
                : "http://schemas.xmlsoap.org/soap/envelope/";
            var prefix = _lookup.LookupPrefix(envelopeNamespace) ?? "soap";
            var faultString = _local
                ? "System.Web.Services.Protocols.SoapException: Server was unable to process request. ---> " + TextoComoFramework(_exception)
                : "Server was unable to process request.";

            writer.WriteStartElement(prefix, "Fault", envelopeNamespace);
            if (soap12)
            {
                writer.WriteStartElement(prefix, "Code", envelopeNamespace);
                writer.WriteElementString(prefix, "Value", envelopeNamespace, prefix + ":Receiver");
                writer.WriteEndElement();
                writer.WriteStartElement(prefix, "Reason", envelopeNamespace);
                writer.WriteStartElement(prefix, "Text", envelopeNamespace);
                var language = CultureInfo.CurrentCulture.TwoLetterISOLanguageName;
                if (string.IsNullOrWhiteSpace(language) || language == "iv")
                {
                    language = "en";
                }

                writer.WriteAttributeString("xml", "lang", "http://www.w3.org/XML/1998/namespace", language);
                writer.WriteString(faultString);
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteStartElement(prefix, "Detail", envelopeNamespace);
                writer.WriteEndElement();
            }
            else
            {
                writer.WriteElementString("faultcode", prefix + ":Server");
                writer.WriteElementString("faultstring", faultString);
                writer.WriteStartElement("detail");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        private static string TextoComoFramework(Exception exception)
        {
            var text = exception.ToString().Replace("\r\n ---> ", " ---> ").Replace("\n ---> ", " ---> ");
            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var kept = new List<string>();
            foreach (var line in lines)
            {
                if (line.IndexOf("System.Reflection.MethodBaseInvoker", StringComparison.Ordinal) >= 0
                    || line.IndexOf("InvokeStub_", StringComparison.Ordinal) >= 0)
                {
                    continue;
                }

                kept.Add(line);
            }

            return string.Join(Environment.NewLine, kept) + Environment.NewLine + "   --- End of inner exception stack trace ---";
        }
    }
}
