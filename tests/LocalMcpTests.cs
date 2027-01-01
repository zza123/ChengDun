using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace ChengDun {
    internal static class LocalMcpTests {
        sealed class Calls {
            internal int Count;
            internal string Tool;
            internal string App;
            internal int Days;
            internal string Data = "{\"ok\":true}";
            internal bool Throw;
            internal Exception Failure;
            internal string Query(string tool, string app, int days) {
                Count++;
                Tool = tool;
                App = app;
                Days = days;
                if (Failure != null) throw Failure;
                if (Throw) throw new InvalidOperationException("INTERNAL_SECRET_DO_NOT_LEAK");
                return Data;
            }
        }

        static string Send(string input, Func<string,string,int,string> query) {
            using (StringReader reader = new StringReader(input)) {
                using (StringWriter writer = new StringWriter()) {
                    LocalMcp.Run(reader, writer, query);
                    return writer.ToString();
                }
            }
        }

        static IDictionary<string,object> ParseObject(string json) {
            return new JavaScriptSerializer().DeserializeObject(json) as IDictionary<string,object>;
        }

        static List<IDictionary<string,object>> Lines(string output) {
            List<IDictionary<string,object>> messages = new List<IDictionary<string,object>>();
            using (StringReader reader = new StringReader(output)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    if (line.Length == 0) continue;
                    IDictionary<string,object> message = ParseObject(line);
                    if (message == null) throw new Exception("Non-object reply");
                    messages.Add(message);
                }
            }
            return messages;
        }

        static IDictionary<string,object> One(string input, Func<string,string,int,string> query) {
            List<IDictionary<string,object>> messages = Lines(Send(input, query));
            if (messages.Count != 1) throw new Exception("Expected one reply");
            return messages[0];
        }

        static IDictionary<string,object> Result(IDictionary<string,object> message) {
            IDictionary<string,object> result = message["result"] as IDictionary<string,object>;
            if (result == null) throw new Exception("Missing result");
            return result;
        }

        static int ErrorCode(IDictionary<string,object> message) {
            if(!message.ContainsKey("error"))return 0;
            IDictionary<string,object> error = message["error"] as IDictionary<string,object>;
            if (error == null) return 0;
            return Convert.ToInt32(error["code"]);
        }

        static string Text(IDictionary<string,object> message) {
            IDictionary<string,object> result = Result(message);
            IList content = result["content"] as IList;
            if (content == null || content.Count != 1) throw new Exception("Missing content");
            IDictionary<string,object> part = content[0] as IDictionary<string,object>;
            if (part == null) throw new Exception("Missing content part");
            return (string)part["text"];
        }

        static string Ping(string id) {
            return "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"ping\"}\n";
        }

        static string Call(string name, string arguments) {
            string args = arguments == null ? "" : ",\"arguments\":" + arguments;
            return "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + name + "\"" + args + "}}\n";
        }

        internal static void Run(Action<bool,string> ok) {
            string[] versions = new string[] { "2025-11-25", "2025-06-18", "2025-03-26" };
            foreach (string version in versions) {
                string input = "{\"jsonrpc\":\"2.0\",\"id\":\"init\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"" +
                    version + "\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}\n";
                IDictionary<string,object> message = One(input, null);
                IDictionary<string,object> result = Result(message);
                IDictionary<string,object> capabilities = result["capabilities"] as IDictionary<string,object>;
                IDictionary<string,object> info = result["serverInfo"] as IDictionary<string,object>;
                ok((string)result["protocolVersion"] == version && (string)message["id"] == "init" &&
                    capabilities != null && capabilities.ContainsKey("tools") && info != null &&
                    !string.IsNullOrEmpty(info["name"] as string) && (string)info["version"] == "0.8.0",
                    "initialize negotiates " + version + " and reports version 0.8.0");
            }
            IDictionary<string,object> fallback = Result(One(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2099-01-01\"}}\n", null));
            ok((string)fallback["protocolVersion"] == "2025-11-25", "initialize falls back to latest supported version");
            IDictionary<string,object> missingVersion = One(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}\n", null);
            ok(ErrorCode(missingVersion) == -32602, "initialize requires protocolVersion");

            Calls calls = new Calls();
            string notifications = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n\n" +
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}\n" + Ping("2");
            List<IDictionary<string,object>> notified = Lines(Send(notifications, calls.Query));
            ok(notified.Count == 1 && Convert.ToInt32(notified[0]["id"]) == 2 && calls.Count == 0,
                "notifications and blank lines produce no replies");
            using (StringReader emptyReader = new StringReader("")) {
                using (StringWriter emptyWriter = new StringWriter()) {
                    ok(LocalMcp.Run(emptyReader, emptyWriter, calls.Query) == 0 && emptyWriter.ToString().Length == 0,
                        "empty input exits cleanly without output");
                }
            }

            IDictionary<string,object> pong = One(Ping("\"abc\""), null);
            ok((string)pong["id"] == "abc" && Result(pong).Count == 0 && (string)pong["jsonrpc"] == "2.0",
                "ping returns empty result and preserves string id");

            IDictionary<string,object> listResult = Result(One("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}\n", null));
            IList tools = listResult["tools"] as IList;
            string[] expected = new string[] {
                "get_security_summary", "get_monitoring_status", "get_app_activity",
                "get_network_changes", "get_alerts", "get_privacy_summary",
                "get_daily_report", "get_startup_changes", "get_system_health",
                "get_dns_status", "get_firewall_status", "get_monitoring_gaps",
                "list_apps", "compare_app_versions", "get_privacy_access",
                "get_app_profile", "get_network_summary", "get_event_evidence", "get_protection_status",
                "get_app_evidence"
            };
            string[] appTools = new string[] {
                "get_app_activity", "get_app_evidence", "list_apps", "get_app_profile", "get_event_evidence",
                "get_alerts", "get_privacy_access", "get_network_changes",
                "get_startup_changes", "compare_app_versions"
            };
            string[] requiredAppTools = new string[] { "get_app_activity", "get_app_evidence" };
            string[] statusTools = new string[] {
                "get_monitoring_status", "get_system_health", "get_dns_status",
                "get_firewall_status", "get_privacy_summary", "get_protection_status"
            };
            ok(tools != null && tools.Count == expected.Length && expected.Length == 20, "tools/list exposes exactly 20 tools");
            List<string> actual = new List<string>();
            bool schemasOk = true;
            bool appRuleOk = true;
            bool daysRuleOk = true;
            bool supportsAppOk = true;
            bool evidenceDescriptionOk = false;
            bool evidenceAnnotationsOk = false;
            if (tools != null) {
                for (int i = 0; i < tools.Count; i++) {
                    IDictionary<string,object> tool = tools[i] as IDictionary<string,object>;
                    if (tool == null) { schemasOk = false; appRuleOk = false; daysRuleOk = false; supportsAppOk = false; continue; }
                    string name = tool["name"] as string;
                    actual.Add(name);
                    bool expectsApp = Array.IndexOf(appTools, name) >= 0;
                    bool expectsRequiredApp = Array.IndexOf(requiredAppTools, name) >= 0;
                    bool expectsDays = Array.IndexOf(statusTools, name) < 0;
                    if (LocalMcp.SupportsApp(name) != expectsApp) supportsAppOk = false;
                    IDictionary<string,object> schema = tool["inputSchema"] as IDictionary<string,object>;
                    if (schema == null) { schemasOk = false; continue; }
                    IDictionary<string,object> properties = schema["properties"] as IDictionary<string,object>;
                    if (properties == null) { schemasOk = false; continue; }
                    IDictionary<string,object> appSchema = properties.ContainsKey("app") ? properties["app"] as IDictionary<string,object> : null;
                    IDictionary<string,object> daysSchema = properties.ContainsKey("days") ? properties["days"] as IDictionary<string,object> : null;
                    bool additional = schema.ContainsKey("additionalProperties") && schema["additionalProperties"] is bool &&
                        !(bool)schema["additionalProperties"];
                    int expectedCount = (expectsApp ? 1 : 0) + (expectsDays ? 1 : 0);
                    bool appShapeOk = expectsApp
                        ? appSchema != null && (string)appSchema["type"] == "string" && !string.IsNullOrEmpty(appSchema["description"] as string)
                        : appSchema == null;
                    bool daysShapeOk = expectsDays
                        ? daysSchema != null && (string)daysSchema["type"] == "integer" &&
                          Convert.ToInt32(daysSchema["minimum"]) == 1 && Convert.ToInt32(daysSchema["maximum"]) == 7 &&
                          Convert.ToInt32(daysSchema["default"]) == 1
                        : daysSchema == null;
                    IList required = schema.ContainsKey("required") ? schema["required"] as IList : null;
                    bool requiredOk;
                    if (expectsRequiredApp) {
                        requiredOk = required != null && required.Count == 1 && (string)required[0] == "app";
                    } else {
                        requiredOk = required == null;
                    }
                    string description = tool["description"] as string;
                    bool descriptionOk = !string.IsNullOrEmpty(description) &&
                        description.IndexOf("truncated", StringComparison.Ordinal) >= 0;
                    if (name == "get_app_evidence") {
                        evidenceDescriptionOk = description != null &&
                            description.IndexOf("per-day application evidence", StringComparison.Ordinal) >= 0 &&
                            description.IndexOf("correlations between read and send times", StringComparison.Ordinal) >= 0 &&
                            description.IndexOf("anonymous targets", StringComparison.Ordinal) >= 0 &&
                            description.IndexOf("whole-machine gaps", StringComparison.Ordinal) >= 0 &&
                            description.IndexOf("Content is unknown", StringComparison.Ordinal) >= 0 &&
                            description.IndexOf("application Id", StringComparison.Ordinal) >= 0;
                        IDictionary<string,object> annotations = tool["annotations"] as IDictionary<string,object>;
                        evidenceAnnotationsOk = annotations != null &&
                            annotations.ContainsKey("readOnlyHint") && annotations["readOnlyHint"] is bool && (bool)annotations["readOnlyHint"] &&
                            annotations.ContainsKey("destructiveHint") && annotations["destructiveHint"] is bool && !(bool)annotations["destructiveHint"] &&
                            annotations.ContainsKey("openWorldHint") && annotations["openWorldHint"] is bool && !(bool)annotations["openWorldHint"];
                    }
                    if (!(properties.Count == expectedCount && appShapeOk && daysShapeOk && requiredOk &&
                        additional && descriptionOk && (string)schema["type"] == "object")) schemasOk = false;
                    if (!appShapeOk || !requiredOk) appRuleOk = false;
                    if (!daysShapeOk) daysRuleOk = false;
                }
            }
            ok(string.Join(",", actual.ToArray()) == string.Join(",", expected), "tools/list tool names and order");
            ok(schemasOk, "tool schemas expose only supported app/days properties and document the truncated flag");
            ok(appRuleOk, "app is exposed only for supported tools and required for get_app_activity and get_app_evidence");
            ok(daysRuleOk, "real-time status tools omit days while history tools expose it");
            ok(evidenceDescriptionOk, "get_app_evidence documents daily evidence, read/send timing, anonymous targets, whole-machine gaps, unknown content and application Id");
            ok(evidenceAnnotationsOk, "get_app_evidence is annotated read-only, non-destructive and closed-world");
            ok(supportsAppOk && !LocalMcp.SupportsApp(null) && !LocalMcp.SupportsApp("") &&
                !LocalMcp.SupportsApp("delete_everything") && !LocalMcp.SupportsApp("GET_ALERTS"),
                "SupportsApp matches the app-capable tool set");

            calls = new Calls();
            IDictionary<string,object> reply = One(Call("get_security_summary", null), calls.Query);
            ok(calls.Count == 1 && calls.Tool == "get_security_summary" && calls.App == "" && calls.Days == 1 &&
                Text(reply) == calls.Data && !Result(reply).ContainsKey("isError") && (string)reply["jsonrpc"] == "2.0",
                "tools/call defaults app and days");
            calls = new Calls();
            reply = One(Call("get_app_activity", "{\"app\":\"微信.exe\",\"days\":7}"), calls.Query);
            ok(calls.Count == 1 && calls.Tool == "get_app_activity" && calls.App == "微信.exe" && calls.Days == 7 &&
                Text(reply) == calls.Data, "tools/call forwards utf8 app and days");
            calls = new Calls();
            calls.Data = "{\"Id\":\"app-01\",\"Daily\":[]}";
            reply = One(Call("get_app_evidence", "{\"app\":\"微信.exe\",\"days\":7}"), calls.Query);
            ok(calls.Count == 1 && calls.Tool == "get_app_evidence" && calls.App == "微信.exe" && calls.Days == 7 &&
                Text(reply) == calls.Data && !Result(reply).ContainsKey("isError"),
                "get_app_evidence forwards utf8 app and days and returns query data unchanged");
            calls = new Calls();
            reply = One(Call("compare_app_versions", "{\"app\":\"demo.exe\"}"), calls.Query);
            ok(calls.Count == 1 && calls.Tool == "compare_app_versions" && calls.App == "demo.exe" && calls.Days == 1,
                "optional app is forwarded and days defaults");
            bool rangeOk = true;
            for (int day = 1; day <= 7; day++) {
                calls = new Calls();
                reply = One(Call("get_alerts", "{\"days\":" + day + "}"), calls.Query);
                if (calls.Count != 1 || calls.Days != day) rangeOk = false;
            }
            ok(rangeOk, "days accepts 1 through 7");

            bool appForwardOk = true;
            foreach (string appTool in appTools) {
                calls = new Calls();
                reply = One(Call(appTool, "{\"app\":\"微信.exe\"}"), calls.Query);
                if (calls.Count != 1 || calls.Tool != appTool || calls.App != "微信.exe" || calls.Days != 1 ||
                    ErrorCode(reply) != 0 || Result(reply).ContainsKey("isError")) appForwardOk = false;
            }
            ok(appForwardOk, "every app-capable tool forwards app and defaults days");
            bool appDefaultOk = true;
            foreach (string appDefaultTool in appTools) {
                if (Array.IndexOf(requiredAppTools, appDefaultTool) >= 0) continue;
                calls = new Calls();
                reply = One(Call(appDefaultTool, null), calls.Query);
                if (calls.Count != 1 || calls.Tool != appDefaultTool || calls.App != "" || calls.Days != 1 ||
                    ErrorCode(reply) != 0 || Result(reply).ContainsKey("isError")) appDefaultOk = false;
            }
            ok(appDefaultOk, "optional app defaults to empty for app-capable tools");

            bool noAppOk = true;
            string[] machineTools = new string[] {
                "get_security_summary", "get_daily_report", "get_monitoring_gaps", "get_network_summary"
            };
            foreach (string machineTool in machineTools) {
                calls = new Calls();
                reply = One(Call(machineTool, "{\"app\":\"demo.exe\"}"), calls.Query);
                if (calls.Count != 0 || ErrorCode(reply) != -32602) noAppOk = false;
            }
            foreach (string statusAppTool in statusTools) {
                calls = new Calls();
                reply = One(Call(statusAppTool, "{\"app\":\"demo.exe\"}"), calls.Query);
                if (calls.Count != 0 || ErrorCode(reply) != -32602) noAppOk = false;
            }
            ok(noAppOk, "whole-machine and real-time status tools reject app");

            bool noDaysOk = true;
            foreach (string statusDaysTool in statusTools) {
                calls = new Calls();
                reply = One(Call(statusDaysTool, "{\"days\":2}"), calls.Query);
                if (calls.Count != 0 || ErrorCode(reply) != -32602) noDaysOk = false;
            }
            ok(noDaysOk, "real-time status tools reject days");
            bool statusRunOk = true;
            foreach (string statusRunTool in statusTools) {
                calls = new Calls();
                reply = One(Call(statusRunTool, "{}"), calls.Query);
                if (calls.Count != 1 || calls.Tool != statusRunTool || calls.App != "" || calls.Days != 1 ||
                    ErrorCode(reply) != 0 || Result(reply).ContainsKey("isError")) statusRunOk = false;
            }
            ok(statusRunOk, "real-time status tools run without arguments");

            bool consistencyOk = true;
            foreach (string checkedTool in expected) {
                bool expectsApp = Array.IndexOf(appTools, checkedTool) >= 0;
                bool expectsDays = Array.IndexOf(statusTools, checkedTool) < 0;
                string daysArgs = Array.IndexOf(requiredAppTools, checkedTool) >= 0 ? "{\"app\":\"demo.exe\",\"days\":2}" : "{\"days\":2}";
                calls = new Calls();
                reply = One(Call(checkedTool, daysArgs), calls.Query);
                if (expectsDays) {
                    if (calls.Count != 1 || calls.Days != 2 || ErrorCode(reply) != 0 ||
                        Result(reply).ContainsKey("isError")) consistencyOk = false;
                } else {
                    if (calls.Count != 0 || ErrorCode(reply) != -32602) consistencyOk = false;
                }
                calls = new Calls();
                reply = One(Call(checkedTool, "{\"app\":\"demo.exe\"}"), calls.Query);
                if (expectsApp) {
                    if (calls.Count != 1 || calls.App != "demo.exe" || ErrorCode(reply) != 0 ||
                        Result(reply).ContainsKey("isError")) consistencyOk = false;
                } else {
                    if (calls.Count != 0 || ErrorCode(reply) != -32602) consistencyOk = false;
                }
            }
            ok(consistencyOk, "schema and runtime accept and reject the same app/days arguments");

            string[] missingApps = new string[] {
                null, "{}", "null", "{\"app\":\"\"}", "{\"app\":\"   \"}", "{\"app\":null}", "{\"app\":42}"
            };
            bool missingOk = true;
            foreach (string requiredAppTool in requiredAppTools) {
                foreach (string missing in missingApps) {
                    calls = new Calls();
                    reply = One(Call(requiredAppTool, missing), calls.Query);
                    if (calls.Count != 0 || ErrorCode(reply) != -32602) missingOk = false;
                }
            }
            ok(missingOk, "get_app_activity and get_app_evidence require a non-empty string app");

            string[] invalidEvidenceArgs = new string[] {
                "{\"app\":\"demo.exe\",\"days\":2,\"extra\":1}", "{\"app\":42,\"days\":2}",
                "{\"app\":\"demo.exe\",\"days\":\"1\"}", "{\"app\":\"demo.exe\",\"days\":0}",
                "{\"app\":\"demo.exe\",\"days\":8}", "{\"app\":\"demo.exe\",\"days\":1.5}",
                "{\"app\":\"demo.exe\",\"days\":true}", "{\"app\":\"demo.exe\",\"days\":null}",
                "[]", "\"x\""
            };
            bool invalidEvidenceOk = true;
            foreach (string invalid in invalidEvidenceArgs) {
                calls = new Calls();
                reply = One(Call("get_app_evidence", invalid), calls.Query);
                if (calls.Count != 0 || ErrorCode(reply) != -32602) invalidEvidenceOk = false;
            }
            ok(invalidEvidenceOk, "get_app_evidence rejects extra, mistyped and out-of-range arguments");

            string[] invalidArgs = new string[] {
                "{\"app\":\"demo.exe\",\"days\":2,\"extra\":1}", "{\"app\":42}",
                "{\"days\":\"1\"}", "{\"days\":0}", "{\"days\":8}", "{\"days\":1.5}",
                "{\"days\":true}", "{\"days\":null}", "[]", "\"x\""
            };
            bool invalidOk = true;
            foreach (string invalid in invalidArgs) {
                calls = new Calls();
                reply = One(Call("get_security_summary", invalid), calls.Query);
                if (calls.Count != 0 || ErrorCode(reply) != -32602) invalidOk = false;
            }
            ok(invalidOk, "extra, mistyped, and out-of-range arguments are rejected");
            calls = new Calls();
            reply = One(Call("get_alerts", "{\"app\":42}"), calls.Query);
            ok(ErrorCode(reply) == -32602 && calls.Count == 0, "app must be a string on app-capable tools");
            calls = new Calls();
            string badAppRaw = Send(Call("get_alerts", "{\"app\":\"" + new string('a', 256) + "SECRET_APP\"}"), calls.Query);
            ok(ErrorCode(Lines(badAppRaw)[0]) == -32602 && calls.Count == 0 &&
                badAppRaw.IndexOf("SECRET_APP", StringComparison.Ordinal) < 0,
                "invalid app value is rejected without echoing it");

            calls = new Calls();
            reply = One(Call("delete_everything", "{}"), calls.Query);
            ok(ErrorCode(reply) == -32602 && calls.Count == 0, "unknown tool is rejected");
            reply = One("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"get_security_summary\",\"arguments\":{},\"extra\":1}}\n", calls.Query);
            ok(ErrorCode(reply) == -32602 && calls.Count == 0, "extra tools/call params rejected");
            reply = One("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"arguments\":{}}}\n", calls.Query);
            ok(ErrorCode(reply) == -32602 && calls.Count == 0, "tools/call requires name");
            string secretArgs = "{\"app\":\"SECRET_ARG\",\"token\":\"SECRET_VALUE\"}";
            string secretReply = Send(Call("get_security_summary", secretArgs), calls.Query);
            ok(ErrorCode(Lines(secretReply)[0]) == -32602 &&
                secretReply.IndexOf("SECRET_ARG", StringComparison.Ordinal) < 0 &&
                secretReply.IndexOf("SECRET_VALUE", StringComparison.Ordinal) < 0,
                "validation errors do not echo arguments");

            calls = new Calls();
            calls.Throw = true;
            string failedRaw = Send(Call("get_security_summary", null), calls.Query);
            List<IDictionary<string,object>> failedMessages = Lines(failedRaw);
            IDictionary<string,object> failedResult = Result(failedMessages[0]);
            ok(calls.Count == 1 && failedMessages.Count == 1 && ErrorCode(failedMessages[0]) == 0 &&
                failedResult["isError"] is bool && (bool)failedResult["isError"] &&
                Text(failedMessages[0]).Contains("查询不可用") &&
                failedRaw.IndexOf("INTERNAL_SECRET_DO_NOT_LEAK", StringComparison.Ordinal) < 0 &&
                failedRaw.IndexOf("InvalidOperationException", StringComparison.Ordinal) < 0,
                "query exceptions are sanitized");
            calls = new Calls();
            calls.Failure = new IOException("AUDIT_BUSY_SECRET");
            string busyRaw = Send(Call("list_apps", null), calls.Query);
            List<IDictionary<string,object>> busyMessages = Lines(busyRaw);
            IDictionary<string,object> busyResult = Result(busyMessages[0]);
            string busyText = Text(busyMessages[0]);
            ok(calls.Count == 1 && busyMessages.Count == 1 && ErrorCode(busyMessages[0]) == 0 &&
                busyResult["isError"] is bool && (bool)busyResult["isError"] &&
                busyText.Contains("审计") && busyText.Contains("稍后") &&
                busyRaw.IndexOf("AUDIT_BUSY_SECRET", StringComparison.Ordinal) < 0 &&
                busyRaw.IndexOf("IOException", StringComparison.Ordinal) < 0,
                "audit busy IOException is reported separately without leaking details");
            calls = new Calls();
            calls.Failure = new UnauthorizedAccessException("UNAUTHORIZED_SECRET");
            string unauthorizedRaw = Send(Call("list_apps", null), calls.Query);
            List<IDictionary<string,object>> unauthorizedMessages = Lines(unauthorizedRaw);
            IDictionary<string,object> unauthorizedResult = Result(unauthorizedMessages[0]);
            string unauthorizedText = Text(unauthorizedMessages[0]);
            ok(calls.Count == 1 && unauthorizedMessages.Count == 1 && ErrorCode(unauthorizedMessages[0]) == 0 &&
                unauthorizedResult["isError"] is bool && (bool)unauthorizedResult["isError"] &&
                unauthorizedText.Contains("未授权") && unauthorizedText.Contains("权限") &&
                unauthorizedRaw.IndexOf("UNAUTHORIZED_SECRET", StringComparison.Ordinal) < 0 &&
                unauthorizedRaw.IndexOf("UnauthorizedAccessException", StringComparison.Ordinal) < 0,
                "unauthorized access is reported separately without leaking details");
            ok(busyText != unauthorizedText &&
                busyText != "查询不可用。请检查澄盾是否正在运行、已开启本次共享且采样有效。",
                "audit busy and unauthorized failures have distinct safe messages");
            calls = new Calls();
            calls.Data = null;
            failedRaw = Send(Call("list_apps", null), calls.Query);
            failedResult = Result(Lines(failedRaw)[0]);
            ok(failedResult["isError"] is bool && (bool)failedResult["isError"], "null query result is sanitized");
            failedRaw = Send(Call("list_apps", null), null);
            failedResult = Result(Lines(failedRaw)[0]);
            ok(failedResult["isError"] is bool && (bool)failedResult["isError"], "missing query is sanitized");

            List<IDictionary<string,object>> malformed = Lines(Send("{not json}\n", null));
            ok(malformed.Count == 1 && ErrorCode(malformed[0]) == -32700 && malformed[0]["id"] == null &&
                !malformed[0].ContainsKey("result"), "malformed JSON returns sanitized parse error");
            IDictionary<string,object> arrayRequest = One("[]\n", null);
            ok(ErrorCode(arrayRequest) == -32600 && arrayRequest["id"] == null, "non-object JSON-RPC request is rejected");
            reply = One("{\"jsonrpc\":\"1.0\",\"id\":1,\"method\":\"ping\"}\n", null);
            ok(ErrorCode(reply) == -32600, "wrong jsonrpc version rejected");
            reply = One("{\"jsonrpc\":\"2.0\",\"id\":1}\n", null);
            ok(ErrorCode(reply) == -32600, "missing method rejected");
            reply = One("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/delete\"}\n", null);
            ok(ErrorCode(reply) == -32601, "unknown method rejected");
            reply = One("{\"jsonrpc\":\"2.0\",\"id\":true,\"method\":\"ping\"}\n", null);
            ok(ErrorCode(reply) == -32600, "invalid id rejected");
            string invalidNotification = "{\"jsonrpc\":\"2.0\",\"method\":\"tools/call\",\"params\":{\"name\":\"get_app_activity\",\"arguments\":{}}}\n";
            ok(Send(invalidNotification, calls.Query).Length == 0, "invalid notification produces no reply");

            calls = new Calls();
            string big = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"get_security_summary\",\"arguments\":{\"app\":\"" +
                new string('a', 70000) + "\"}}}\n";
            List<IDictionary<string,object>> limited = Lines(Send(big + Ping("9"), calls.Query));
            ok(limited.Count == 2 && ErrorCode(limited[0]) == -32700 && Convert.ToInt32(limited[1]["id"]) == 9 &&
                calls.Count == 0, "overlong line rejected and stream continues");
            string deep = new string('[', 40) + new string(']', 40);
            string deepLine = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":" + deep + "}\n";
            List<IDictionary<string,object>> nested = Lines(Send(deepLine + Ping("10"), calls.Query));
            ok(nested.Count == 2 && ErrorCode(nested[0]) == -32700 && Convert.ToInt32(nested[1]["id"]) == 10,
                "overly nested JSON rejected and stream continues");

            string multi = Ping("1").Replace("\n", "\r\n") + Ping("\"two\"");
            List<IDictionary<string,object>> multiple = Lines(Send(multi, null));
            ok(multiple.Count == 2 && Convert.ToInt32(multiple[0]["id"]) == 1 && (string)multiple[1]["id"] == "two",
                "multiple lines and CRLF are handled");
        }
    }
}
