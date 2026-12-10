(function () {
  if (window.__envInjecte) return;
  window.__envInjecte = true;

  var agent = {{UA}};
  var plateforme = {{PLATFORM}};
  var versionPlateforme = {{PLATFORM_VERSION}};
  var contacts = {{MAX_TOUCH}};
  var largeur = {{SCREEN_WIDTH}};
  var hauteur = {{SCREEN_HEIGHT}};
  var densite = {{DPR}};
  var marques = {{BRANDS}};
  var listeComplete = {{FULL_VERSION_LIST}};
  var versionComplete = {{UA_FULL_VERSION}};
  var architecture = {{ARCHITECTURE}};
  var bits = {{BITNESS}};
  var modele = {{MODEL}};
  var mobile = {{MOBILE}};

  var donneesAgent = {
    brands: marques,
    mobile: mobile,
    platform: plateforme,
    getHighEntropyValues: function () {
      return Promise.resolve({
        brands: marques,
        mobile: mobile,
        platform: plateforme,
        platformVersion: versionPlateforme,
        architecture: architecture,
        bitness: bits,
        model: modele,
        uaFullVersion: versionComplete,
        fullVersionList: listeComplete
      });
    }
  };

  Object.defineProperty(Navigator.prototype, "userAgent", {
    configurable: true,
    get: function () { return agent; }
  });
  Object.defineProperty(Navigator.prototype, "platform", {
    configurable: true,
    get: function () { return plateforme; }
  });
  Object.defineProperty(Navigator.prototype, "maxTouchPoints", {
    configurable: true,
    get: function () { return contacts; }
  });
  Object.defineProperty(Navigator.prototype, "userAgentData", {
    configurable: true,
    get: function () { return donneesAgent; }
  });
  Object.defineProperty(Screen.prototype, "width", {
    configurable: true,
    get: function () { return largeur; }
  });
  Object.defineProperty(Screen.prototype, "height", {
    configurable: true,
    get: function () { return hauteur; }
  });
  Object.defineProperty(Screen.prototype, "availWidth", {
    configurable: true,
    get: function () { return largeur; }
  });
  Object.defineProperty(Screen.prototype, "availHeight", {
    configurable: true,
    get: function () { return hauteur; }
  });
  Object.defineProperty(window, "devicePixelRatio", {
    configurable: true,
    get: function () { return densite; }
  });
})();
