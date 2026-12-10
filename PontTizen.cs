namespace XboxTVClient;

/// <summary>
/// Pont Tizen injecté avant les scripts de page, uniquement si js_bridge est vrai.
/// </summary>
internal static class PontTizen
{
    public static string Script { get; } = """
        (function () {
          if (window.__pontXbox) return;
          window.__pontXbox = true;

          function poster(objet) {
            try {
              if (window.chrome && window.chrome.webview)
                window.chrome.webview.postMessage(JSON.stringify(objet));
            } catch (e) {}
          }

          function tranche(texte, max) {
            texte = texte == null ? "" : String(texte);
            return texte.length <= max ? texte : texte.slice(0, max);
          }

          function serialiserArgs(args) {
            try {
              var liste = [];
              for (var i = 0; i < args.length; i++) {
                var v = args[i];
                if (v == null || typeof v === "number" || typeof v === "boolean" || typeof v === "string")
                  liste.push(v);
                else if (typeof v === "function")
                  liste.push("[function]");
                else {
                  try { liste.push(JSON.parse(JSON.stringify(v))); }
                  catch (e) { liste.push(String(v)); }
                }
              }
              return tranche(JSON.stringify(liste), 200);
            } catch (e2) {
              try { return tranche(String(args), 200); } catch (e3) { return ""; }
            }
          }

          var exclus = {
            then: true,
            constructor: true,
            toString: true,
            valueOf: true
          };

          var listenerAvplay = null;
          var appInfoEventCb = null;
          var appInfoWatchId = 0;
          var appInfoCourant = {
            id: "org.tizen.xbox",
            name: "Xbox",
            iconPath: "",
            packageId: "org.tizen.xbox",
            version: "1.0.0"
          };

          function serialiserValeur(valeur) {
            try {
              if (valeur == null || typeof valeur === "number" || typeof valeur === "boolean" || typeof valeur === "string")
                return tranche(JSON.stringify(valeur), 500);
              if (typeof valeur === "function")
                return "[function]";
              try { return tranche(JSON.stringify(valeur), 500); }
              catch (e) { return tranche(String(valeur), 500); }
            } catch (e2) {
              return "";
            }
          }

          function noterResolu(chemin, valeur) {
            poster({ type: "pont-resolu", chemin: chemin, valeur: serialiserValeur(valeur) });
          }

          function repondreAsync(chemin, success, valeur) {
            noterResolu(chemin, valeur);
            if (typeof success === "function") {
              setTimeout(function () { success(valeur); }, 0);
            }
            return undefined;
          }

          var feuilles = {
            "tizen.application.getCurrentApplication": function () {
              // appId/name = contrat demandé ; appInfo.packageId/id = source du suffixe ".Service".
              return {
                appId: appInfoCourant.id,
                name: appInfoCourant.name,
                appInfo: {
                  id: appInfoCourant.id,
                  name: appInfoCourant.name,
                  iconPath: appInfoCourant.iconPath,
                  packageId: appInfoCourant.packageId,
                  version: appInfoCourant.version
                }
              };
            },
            "tizen.application.getAppInfo": function () {
              return {
                id: appInfoCourant.id,
                name: appInfoCourant.name,
                iconPath: appInfoCourant.iconPath,
                packageId: appInfoCourant.packageId,
                version: appInfoCourant.version
              };
            },
            "tizen.application.launchAppControl": function (control, id, ok, ko, options) {
              var demande = "";
              if (id != null && String(id).length > 0)
                demande = String(id);
              else if (control && typeof control === "object") {
                if (control.applicationId != null) demande = String(control.applicationId);
                else if (control.appId != null) demande = String(control.appId);
              }
              var appId = demande;
              // La page fait souvent packageId+".Service" ; sans packageId elle envoie "undefined.Service".
              if (!appId || appId === "undefined.Service" || appId === ".Service")
                appId = appInfoCourant.packageId + ".Service";
              poster({ type: "pont-resolu", chemin: "tizen.application.launchAppControl", valeur: serialiserValeur({ demande: demande, retour: appId }) });
              if (appId.length >= 8 && appId.slice(-8) === ".Service") {
                poster({ type: "pont-service", appId: appId, heure: new Date().toISOString() });
              }
              if (typeof ok === "function") {
                setTimeout(function () { ok(appId); }, 0);
              }
              return undefined;
            },
            "tizen.application.addAppInfoEventListener": function (cb) {
              appInfoEventCb = cb;
              var watchId = ++appInfoWatchId;
              var info = {
                id: appInfoCourant.id,
                name: appInfoCourant.name,
                iconPath: appInfoCourant.iconPath,
                packageId: appInfoCourant.packageId,
                version: appInfoCourant.version
              };
              setTimeout(function () {
                try {
                  if (typeof cb === "function")
                    cb(info);
                  else if (cb && typeof cb.oninstalled === "function")
                    cb.oninstalled(info);
                } catch (e) {}
              }, 0);
              return watchId;
            },
            "tizen.application.removeAppInfoEventListener": function (watchId) {
              appInfoEventCb = null;
              return undefined;
            },
            "tizen.application.getAppsContext": function (ok, ko) {
              return repondreAsync("tizen.application.getAppsContext", ok, []);
            },
            "tizen.systeminfo.getCapabilities": function () { return {}; },
            "tizen.systeminfo.getPropertyValue": function (prop, success, error) {
              var nom = String(prop);
              var valeur = {};
              if (nom === "BUILD") {
                valeur = {
                  model: "UN55TU8005",
                  buildVersion: "T-HKM6DEUC-1490.3",
                  manufacturer: "Samsung",
                  buildDate: "2024-01-01",
                  variant: "T-HKM6DEUC"
                };
              } else if (nom === "DISPLAY") {
                valeur = { resolutionWidth: 1920, resolutionHeight: 1080, dpiX: 96, dpiY: 96 };
              } else if (nom === "WIFI_NETWORK" || nom === "NETWORK") {
                valeur = { status: "ON", ssid: "", ipAddress: "0.0.0.0" };
              } else if (nom === "DEVICE_ORIENTATION") {
                valeur = { status: "LANDSCAPE_PRIMARY", isAutoRotation: false };
              } else if (nom === "LOCALE") {
                valeur = { language: "fr_FR", country: "FR" };
              }
              return repondreAsync("tizen.systeminfo.getPropertyValue:" + nom, success, valeur);
            },
            "tizen.filesystem.openFile": function () {
              return {
                readString: function () {
                  var vide = "";
                  noterResolu("tizen.filesystem.openFile.readString", vide);
                  return vide;
                },
                close: function () {}
              };
            },
            "tizen.tvinputdevice.getSupportedKeys": function () { return []; },
            "avplay.getState": function () { return "IDLE"; },
            "avplay.getCurrentTime": function () { return 0; },
            "avplay.getDuration": function () { return 0; },
            "avplay.open": function () {},
            "avplay.prepareAsync": function () {},
            "avplay.play": function () {},
            "avplay.pause": function () {},
            "avplay.stop": function () {},
            "avplay.close": function () {},
            "avplay.seekTo": function () {},
            "avplay.setDisplayRect": function () {},
            "avplay.setStreamingProperty": function () {},
            "avplay.setListener": function (obj) { listenerAvplay = obj; },
            "webapis.productinfo.getModel": function () { return "UN55TU8005"; },
            "webapis.productinfo.getModelCode": function () { return "UN55TU8005"; },
            "webapis.productinfo.getSmartTVServerVersion": function () { return "2.0.0-20240101"; },
            "webapis.productinfo.isUdPanelSupported": function () { return true; },
            "webapis.productinfo.getDuid": function () { return "a1b2c3d4e5f60718"; },
            "webapis.network.getActiveConnectionType": function () { return "WIFI"; }
          };

          function enveloppeFeuille(chemin, impl) {
            return function () {
              poster({ type: "pont-exec", chemin: chemin, args: serialiserArgs(arguments) });
              var resultat = impl.apply(this, arguments);
              // Ces chemins journalisent déjà via repondreAsync / pont-resolu dédié.
              if (chemin !== "tizen.systeminfo.getPropertyValue"
                  && chemin !== "tizen.application.launchAppControl"
                  && chemin !== "tizen.application.getAppsContext")
                noterResolu(chemin, resultat);
              return resultat;
            };
          }

          function estExclu(prop) {
            return prop === Symbol.toPrimitive || (typeof prop === "string" && exclus[prop]);
          }

          function valeurExclue(prop) {
            if (prop === Symbol.toPrimitive) return function () { return ""; };
            if (prop === "then") return undefined;
            if (prop === "constructor") return Function;
            if (prop === "toString") return function () { return ""; };
            if (prop === "valueOf") return function () { return ""; };
            return undefined;
          }

          function creer(chemin, commeObjet) {
            var cible = commeObjet ? {} : function () {};
            return new Proxy(cible, {
              get: function (target, prop) {
                if (estExclu(prop))
                  return valeurExclue(prop);
                if (typeof prop !== "string")
                  return undefined;
                var suite = chemin + "." + prop;
                poster({ type: "pont-appel", chemin: suite });
                if (Object.prototype.hasOwnProperty.call(feuilles, suite))
                  return enveloppeFeuille(suite, feuilles[suite]);
                return creer(suite, false);
              },
              has: function (target, prop) {
                if (estExclu(prop) || typeof prop !== "string")
                  return false;
                return true;
              },
              apply: function (target, thisArg, args) {
                poster({ type: "pont-exec", chemin: chemin, args: serialiserArgs(args) });
                if (Object.prototype.hasOwnProperty.call(feuilles, chemin)) {
                  var resultat = feuilles[chemin].apply(thisArg, args);
                  if (chemin !== "tizen.systeminfo.getPropertyValue"
                      && chemin !== "tizen.application.launchAppControl"
                      && chemin !== "tizen.application.getAppsContext")
                    noterResolu(chemin, resultat);
                  return resultat;
                }
                return creer(chemin, true);
              },
              construct: function (target, args) {
                poster({ type: "pont-exec", chemin: chemin, args: serialiserArgs(args) });
                return creer(chemin, true);
              }
            });
          }

          var tizenRef = window.tizen;
          var webapisRef = window.webapis;
          var avplayRef = window.avplay;
          var b2bapisRef = window.b2bapis;
          if (typeof tizenRef === "undefined") {
            tizenRef = creer("tizen", true);
            window.tizen = tizenRef;
          }
          if (typeof webapisRef === "undefined") {
            webapisRef = creer("webapis", true);
            window.webapis = webapisRef;
          }
          if (typeof avplayRef === "undefined") {
            avplayRef = creer("avplay", true);
            window.avplay = avplayRef;
          }
          if (typeof b2bapisRef === "undefined") {
            b2bapisRef = creer("b2bapis", true);
            window.b2bapis = b2bapisRef;
          }

          if (window.top !== window)
            return;

          var delai3 = 0;
          var delai8 = 0;
          function posterEtat() {
            poster({
              type: "pont-etat",
              tizen: typeof window.tizen,
              avplay: typeof window.avplay,
              remplace_par_page: window.tizen !== tizenRef,
              guid_ua: navigator.userAgent.includes("FC4A1DA2-711C-4E9C-BC7F-047AF8A672EA")
            });
          }
          function planifierEtat() {
            try { clearTimeout(delai3); } catch (e) {}
            try { clearTimeout(delai8); } catch (e2) {}
            delai3 = setTimeout(posterEtat, 3000);
            delai8 = setTimeout(posterEtat, 8000);
          }

          var pushState = history.pushState;
          history.pushState = function () {
            var resultat = pushState.apply(this, arguments);
            planifierEtat();
            return resultat;
          };
          var replaceState = history.replaceState;
          history.replaceState = function () {
            var resultat = replaceState.apply(this, arguments);
            planifierEtat();
            return resultat;
          };
          window.addEventListener("popstate", planifierEtat);
          planifierEtat();
        })();
        """;
}
