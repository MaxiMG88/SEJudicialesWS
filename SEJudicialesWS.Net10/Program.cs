using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml;
using log4net;
using log4net.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SEJudicialesWS;
using SoapCore;
using System.ServiceModel.Channels;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSoapCore();
AsmxHosting.AddAsmxFaults(builder.Services);
builder.Services.AddTransient<ConsultaDeCuentas>();

var app = builder.Build();

var pathBase = Environment.GetEnvironmentVariable("ASPNETCORE_PATHBASE");
if (!string.IsNullOrWhiteSpace(pathBase))
{
    app.UsePathBase(pathBase);
}

var logConfig = Path.Combine(AppContext.BaseDirectory, "log4net.config");
XmlConfigurator.Configure(LogManager.GetRepository(Assembly.GetExecutingAssembly()), new FileInfo(logConfig));

const string asmxPath = "/ConsultaDeCuentas.asmx";
AsmxHosting.UseStaticMetadata(
    app,
    asmxPath,
    Path.Combine(AppContext.BaseDirectory, "Wsdl", "ConsultaDeCuentas.wsdl"),
    Path.Combine(AppContext.BaseDirectory, "Wsdl", "ConsultaDeCuentas.disco"));
AsmxHosting.UseHttpBindings<ConsultaDeCuentas>(app, asmxPath);

var soap11Namespaces = new XmlNamespaceManager(new NameTable());
soap11Namespaces.AddNamespace("soap", "http://schemas.xmlsoap.org/soap/envelope/");
var soap12Namespaces = new XmlNamespaceManager(new NameTable());
soap12Namespaces.AddNamespace("soap", "http://www.w3.org/2003/05/soap-envelope");

((IEndpointRouteBuilder)app).UseSoapEndpoint<ConsultaDeCuentas>(opt =>
    {
        opt.Path = asmxPath;
        opt.CaseInsensitivePath = true;
        opt.SoapSerializer = SoapSerializer.XmlSerializer;
        opt.IndentXml = false;
        opt.OmitXmlDeclaration = false;
        opt.NormalizeNewLines = false;
        opt.GenerateSoapActionWithoutContractName = true;
        opt.UseLegacyWsdlNaming = true;
        opt.EncoderOptions = new[]
        {
            new SoapEncoderOptions
            {
                MessageVersion = MessageVersion.Soap11,
                WriteEncoding = new UTF8Encoding(false),
                BindingName = "ConsultaDeCuentasSoap",
                PortName = "ConsultaDeCuentasSoap",
                XmlNamespaceOverrides = soap11Namespaces
            },
            new SoapEncoderOptions
            {
                MessageVersion = MessageVersion.Soap12,
                WriteEncoding = new UTF8Encoding(false),
                BindingName = "ConsultaDeCuentasSoap12",
                PortName = "ConsultaDeCuentasSoap12",
                XmlNamespaceOverrides = soap12Namespaces
            }
        };
    });

app.Run();
