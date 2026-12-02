using System;
using System.Collections.Generic;
using System.Web;
using log4net;
using log4net.Config;

namespace SEJudicialesWS
{
    public class Global : HttpApplication
    {
        private readonly ILog _log = LogManager.GetLogger("Application");

        protected void Application_Start(object sender, EventArgs e)
        {
            XmlConfigurator.Configure();
        }

        protected void Session_Start(object sender, EventArgs e)
        {

        }

        protected void Application_BeginRequest(object sender, EventArgs e)
        {
            if (!_log.IsDebugEnabled) return;

            var vacios = new List<string>();
            var request = ((HttpApplication)sender).Request;
            _log.DebugFormat(" BEGIN ".PadRight(80, '*'));
            foreach (var key in request.ServerVariables.AllKeys)
            {
                var value = request.ServerVariables[key];
                if (string.IsNullOrEmpty(value))
                {
                    vacios.Add(key);
                    continue;
                }
                _log.DebugFormat("{0}: {1}", key, request.ServerVariables[key]);
            }
            _log.DebugFormat("EMPTY: {0}", string.Join(",", vacios.ToArray()));
            _log.DebugFormat(" END ".PadRight(80, '*'));
        }

        protected void Application_AuthenticateRequest(object sender, EventArgs e)
        {

        }

        protected void Application_Error(object sender, EventArgs e)
        {
            _log.FatalFormat("{0}: {1}", ((HttpApplication)sender).Request.Path, Server.GetLastError());
        }

        protected void Session_End(object sender, EventArgs e)
        {

        }

        protected void Application_End(object sender, EventArgs e)
        {

        }
    }
}