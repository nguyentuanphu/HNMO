// plain javascript to make JS Interop easier

declare const System: {
    import<T = unknown>(moduleName: string): Promise<T>;
};

interface LiveMapStats {
    domElement: HTMLElement;
    update(): void;
}

declare const Stats: (new () => LiveMapStats) | undefined;

interface SelectedMapObjectData {
    readonly id: number | string;
    readonly name: string;
    readonly x: number | string;
    readonly y: number | string;
    readonly level?: number | string;
    readonly masterLevel?: number | string;
}

interface MonsterFilterMatch {
    readonly id: number;
    readonly name: string;
    readonly x: number;
    readonly y: number;
}

interface MapAppInstance {
    dispose(): void;
    highlightByName?(playerName: string): boolean;
    selectObject?(objectId: number): boolean;
    setMonsterFilter?(mode: number, text: string): void;
    getMonsterFilterMatches?(): MonsterFilterMatch[];
}

interface MapAppModule {
    MapApp: new (
        stats: LiveMapStats | null,
        serverId: number | string,
        mapId: string,
        container: HTMLElement | null,
        onPickObjectHandler: (data: SelectedMapObjectData) => void,
    ) => MapAppInstance;
}

interface MapAppRegistration {
    isCancelled: boolean;
    stats: LiveMapStats | null;
}

interface MapLauncherWindow extends Window {
    mapApps: Record<string, Record<string, MapAppInstance>>;
    mapAppRegistrations: Record<string, MapAppRegistration>;
    [dynamicKey: string]: unknown;
}

function getLauncherWindow(): MapLauncherWindow {
    return window as unknown as MapLauncherWindow;
}

function getMapApp(serverId: number | string, mapId: string): MapAppInstance | undefined {
    const win = getLauncherWindow();
    const serverKey = String(serverId);
    return win.mapApps?.[serverKey]?.[mapId];
}

const win = getLauncherWindow();
win.mapApps = {};

// Keeps track of the created maps, so that their loading can be cancelled when
// the page is left before the MapApp module resolved, and so that the stats
// element can be removed again when the map is disposed.
win.mapAppRegistrations = {};

function CreateMap(serverId: number | string, mapId: string, containerId: string, appId: string): Promise<void> {
    console.debug("Creating map; serverId: ", serverId, ", mapId: ", mapId, ", containerId: ", containerId, ", appId: ", appId);

    let stats: LiveMapStats | null = null;
    if (typeof Stats === "function") {
        stats = new Stats();
        stats.domElement.style.position = "static";
        document.getElementById(containerId)?.after(stats.domElement);
    }

    const registration: MapAppRegistration = { isCancelled: false, stats };
    const launcherWin = getLauncherWindow();
    launcherWin.mapAppRegistrations[appId] = registration;

    // The returned promise resolves when the world exists, so the server doesn't send any
    // objects to it before.
    return System.import<MapAppModule>("MapApp")
        .then((module) => {
            console.debug("MapApp module resolved");
            if (registration.isCancelled) {
                // The map was disposed before the module was loaded. Creating the
                // MapApp now would start a rendering loop which never stops.
                console.debug("MapApp creation was cancelled");
                return;
            }

            const serverKey = String(serverId);
            launcherWin.mapApps[serverKey] = launcherWin.mapApps[serverKey] || {};
            const app = new module.MapApp(stats, serverId, mapId, document.getElementById(containerId), (data) => {
                const info = document.getElementById("selected_info");
                if (info) {
                    info.style.display = "block";
                    const nameEl = document.getElementById("objectData_name");
                    const idEl = document.getElementById("objectData_id");
                    const xEl = document.getElementById("objectData_x");
                    const yEl = document.getElementById("objectData_y");
                    if (nameEl) {
                        nameEl.textContent = data.name.split(" - Id:")[0] ?? "";
                    }
                    if (idEl) {
                        idEl.textContent = String(data.id);
                    }
                    if (xEl) {
                        xEl.textContent = String(data.x);
                    }
                    if (yEl) {
                        yEl.textContent = String(data.y);
                    }
                    const levelContainer = document.getElementById("objectData_level_container");
                    const levelElement = document.getElementById("objectData_level");
                    if (levelContainer && levelElement) {
                        if (data.level) {
                            levelContainer.style.display = "inline";
                            levelElement.textContent = String(data.level) + (data.masterLevel ? " (+" + String(data.masterLevel) + " master)" : "");
                        } else {
                            levelContainer.style.display = "none";
                        }
                    }
                }
            });
            launcherWin.mapApps[serverKey][mapId] = app;
            launcherWin[appId] = app;
        })
        .catch((error: unknown) => {
            // The server can't do anything about it, so the error isn't passed on to it.
            console.error("Creating the map failed", error);
        });
}

function DisposeMap(identifier: string): void {
    console.debug("Disposing map; containerId: ", identifier);
    const launcherWin = getLauncherWindow();
    const registration = launcherWin.mapAppRegistrations[identifier];
    if (registration) {
        // If the MapApp module didn't resolve yet, this prevents the creation of a
        // MapApp which would never be disposed.
        registration.isCancelled = true;
        delete launcherWin.mapAppRegistrations[identifier];
        RemoveStatsElement(registration.stats);
    }

    const map = launcherWin[identifier] as MapAppInstance | undefined;
    if (map) {
        map.dispose();
        if (launcherWin.mapApps) {
            for (const serverId in launcherWin.mapApps) {
                for (const mapId in launcherWin.mapApps[serverId]) {
                    if (launcherWin.mapApps[serverId][mapId] === map) {
                        delete launcherWin.mapApps[serverId][mapId];
                    }
                }
            }
        }
        delete launcherWin[identifier];
    }
}

function RemoveStatsElement(stats: LiveMapStats | null): void {
    const element = stats?.domElement;
    if (element?.parentNode) {
        element.parentNode.removeChild(element);
    }
}

function HighlightFollowedPlayer(serverId: number | string, mapId: string, playerName: string): boolean {
    const app = getMapApp(serverId, mapId);
    if (app?.highlightByName) {
        return app.highlightByName(playerName);
    }
    return false;
}

function SelectMapObject(serverId: number | string, mapId: string, objectId: number): boolean {
    const app = getMapApp(serverId, mapId);
    if (app?.selectObject) {
        return app.selectObject(objectId);
    }
    return false;
}

// Shows only the monsters whose name matches the text (mode: 0 = contains, 1 = starts with,
// 2 = ends with); an empty text shows all monsters again.
function SetMapMonsterFilter(serverId: number | string, mapId: string, mode: number, text: string): boolean {
    const app = getMapApp(serverId, mapId);
    if (app?.setMonsterFilter) {
        app.setMonsterFilter(mode, text);
        return true;
    }
    return false;
}

// Gets the monsters which match the monster filter, with their name and position.
function GetMapMonsterFilterMatches(serverId: number | string, mapId: string): MonsterFilterMatch[] {
    const app = getMapApp(serverId, mapId);
    if (app?.getMonsterFilterMatches) {
        return app.getMonsterFilterMatches();
    }
    return [];
}
