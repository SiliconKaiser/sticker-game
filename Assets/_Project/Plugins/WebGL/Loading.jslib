// Tells the web page (Assets/WebGLTemplates/Fill) that the game is ready, so it takes its loading screen down.
mergeInto(LibraryManager.library, {
  LoadingDone: function () {
    if (!window.onGameReady)
      throw new Error("The page has no onGameReady: is the build using the Fill template?");
    window.onGameReady();
  }
});
