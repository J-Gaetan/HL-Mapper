// Genere par HL Map Bridge. Repond a /hlcheck.
const CHECK = "__NAME__:check";

Events.on(CHECK, (ids) => {
  let live = 0;
  let far = 0;
  const failed = [];
  for (const id of ids) {
    const state = World.worldObjectState(id);
    if (!state) far++;
    else if (state.spawnFailed) failed.push(id);
    else if (state.actorLive) live++;
    else far++;
  }
  Events.emitServer("__NAME__:checked", { live, far, failed });
});

// /<ressource> debug : dessine ou efface zones, barrieres et trajets, pour l'admin seul.
let drawn = [];
Events.on("__NAME__:debug", (shapes) => {
  if (drawn.length) {
    for (const key of drawn) Shapes.destroy(key);
    drawn = [];
    return;
  }
  for (const { id, color, shape } of shapes) {
    try {
      Shapes.create(id, { ...shape, color });
      drawn.push(id);
    } catch (error) {
      console.error(`Forme ${id} refusee :`, String(error));
    }
  }
});
