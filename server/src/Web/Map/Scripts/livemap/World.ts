import * as THREE from "three";

import { Attacks } from "./Attack";
import { createTerrainShader } from "./TerrainShader";
import { Player } from "./Player";
import { Attackable, attackableAlphaMapTexture, getDisplayName } from "./Attackable";
import { GameObject } from "./GameObject";
import { NonPlayerCharacter as NPC } from "./NonPlayerCharacter";
import { logDebug } from "./Debug";

import { MonsterFilterMatch, MonsterFilterMode, NpcData, PlayerData, ObjectData, Step } from "./Types";

export class World extends THREE.Object3D {
    private static readonly sideLength: number = 256;
    private static readonly rotationAnimationId: number = 122;

    private objects:
        {
            [id: number]: GameObject,
        };
    private attacks: Attacks;
    private terrainMesh: THREE.Mesh;
    private terrainMaterial: THREE.ShaderMaterial;
    private terrainTexture: THREE.Texture | null = null;
    private lastLabelObjectId: number | null = null;
    private isDisposed: boolean = false;
    private dirty: boolean = true;
    private monsterFilterMode: MonsterFilterMode = MonsterFilterMode.Contains;

    /* The lower-cased text of the monster filter; empty when no filter is set. */
    private monsterFilterText: string = "";

    /**
     * Constructs a new World object. Automatically initializes and updates
     * its containing objects using the WorldUpdater which communicates with the server via SignalR.
     * @param serverId - The id of the server where the map is hosted.
     * @param mapId - The id of the map (GUID string).
     */
    constructor(serverId: number, mapId: string) {
        super();
        this.objects = {};

        const attacksZ = 100;
        this.attacks = new Attacks();
        this.attacks.position.z = attacksZ;
        this.add(this.attacks);

        const segments = 1;

        this.terrainMaterial = new THREE.ShaderMaterial(createTerrainShader());
        this.terrainMesh = new THREE.Mesh(
            new THREE.PlaneGeometry(World.sideLength, World.sideLength, segments, segments),
            this.terrainMaterial);
        this.add(this.terrainMesh);

        const textureLoader = new THREE.TextureLoader();
        textureLoader.load("terrain/" + serverId + "/" + mapId, (texture: THREE.Texture) => {
            if (this.isDisposed) {
                texture.dispose();
                return;
            }

            texture.magFilter = THREE.NearestFilter;
            this.terrainTexture = texture;
            this.terrainMaterial.uniforms.tColor.value = texture;
            this.markDirty();
        });
    }

    /**
     * Marks the world as needing a redraw on the next animation frame.
     */
    public markDirty(): void {
        this.dirty = true;
    }

    /**
     * Consumes and returns whether the world changed since the last render.
     */
    public consumeDirty(): boolean {
        const wasDirty = this.dirty;
        this.dirty = false;
        return wasDirty;
    }

    /**
     * Updates attacks each frame (player highlights update on change).
     */
    public update(): void {
        this.attacks.update();
    }

    /**
     * Adds or updates a batch of NPCs in a single interop call.
     * @param npcs - The NPC data array from the server.
     */
    public async addOrUpdateNpcs(npcs: NpcData[]): Promise<void> {
        if (!npcs || npcs.length === 0) {
            return;
        }

        if (attackableAlphaMapTexture === undefined) {
            const waitTimeMs = 50;
            while (attackableAlphaMapTexture === undefined) {
                await new Promise((resolve) => setTimeout(resolve, waitTimeMs));
            }
        }

        for (const npcData of npcs) {
            const obj = this.getObjectById(npcData.id);
            if (obj === undefined || obj === null) {
                logDebug("Adding npc", npcData);
                this.addNpc(npcData);
            } else {
                logDebug("Updating npc", npcData);
                obj.respawn(npcData);
                this.applyMonsterFilter(obj);
            }
        }

        this.markDirty();
    }

    /**
     * Adds a new NPC or updates an existing one.
     * @param npcData - The NPC data from the server.
     */
    public async addOrUpdateNpc(npcData: NpcData): Promise<void> {
        const obj = this.getObjectById(npcData.id);
        if (obj === undefined || obj === null) {
            const waitTimeMs = 50;
            while (attackableAlphaMapTexture === undefined) {
                await new Promise((resolve) => setTimeout(resolve, waitTimeMs));
            }

            logDebug("Adding npc", npcData);
            this.addNpc(npcData);
        } else {
            logDebug("Updating npc", npcData);
            obj.respawn(npcData);
            this.applyMonsterFilter(obj);
        }

        this.markDirty();
    }

    /**
     * Adds or updates a batch of players in a single interop call.
     * @param players - The player data array from the server.
     */
    public async addOrUpdatePlayers(players: PlayerData[]): Promise<void> {
        if (!players || players.length === 0) {
            return;
        }

        if (attackableAlphaMapTexture === undefined) {
            const waitTimeMs = 50;
            while (attackableAlphaMapTexture === undefined) {
                await new Promise((resolve) => setTimeout(resolve, waitTimeMs));
            }
        }

        for (const playerData of players) {
            const obj = this.getObjectById(playerData.id);
            if (obj === undefined || obj === null) {
                logDebug("Adding player", playerData);
                this.addPlayer(playerData);
            } else {
                logDebug("Updating player", playerData, obj.data);
                obj.respawn(playerData);
            }
        }

        this.markDirty();
    }

    /**
     * Adds a new player or updates an existing one.
     * @param playerData - The player data from the server.
     */
    public async addOrUpdatePlayer(playerData: PlayerData): Promise<void> {
        const obj = this.getObjectById(playerData.id);
        if (obj === undefined || obj === null) {
            const waitTimeMs = 50;
            while (attackableAlphaMapTexture === undefined) {
                await new Promise((resolve) => setTimeout(resolve, waitTimeMs));
            }

            logDebug("Adding player", playerData);
            this.addPlayer(playerData);
        } else {
            logDebug("Updating player", playerData, obj.data);
            obj.respawn(playerData);
        }

        this.markDirty();
    }

    /**
     * Marks an object as killed and plays its death animation.
     * @param killedObjectId - The id of the killed object.
     * @param killerObjectId - The id of the killer.
     */
    public killObject(killedObjectId: number, killerObjectId: number): void {
        const killedObject = this.getObjectById(killedObjectId);
        if (killedObject) {
            killedObject.gotKilled();
            this.markDirty();
        }
    }

    /**
     * Moves an object to a new position with optional walking animation.
     * @param id - The object id.
     * @param newX - The target X coordinate.
     * @param newY - The target Y coordinate.
     * @param moveType - The movement type.
     * @param walkDelay - Delay between walk steps.
     * @param steps - Array of walk steps.
     */
    public objectMoved(id: number, newX: number, newY: number, moveType: any, walkDelay: number = 0, steps: Step[] | null = null): void {
        const obj = this.getObjectById(id);
        if (obj) {
            obj.moveTo(newX, newY, moveType, walkDelay, steps ?? []);
            this.markDirty();
        }
    }

    /**
     * Plays a skill animation from one object to another.
     * @param playerId - The id of the player casting the skill.
     * @param targetId - The id of the target.
     * @param skill - The skill identifier.
     */
    public addSkillAnimation(playerId: number, targetId: number, skill: number): void {
        const animating = this.getObjectById(playerId);
        const target = this.getObjectById(targetId);
        this.attacks.addAttack(animating, target);
        this.markDirty();
        // todo add effect
    }

    /**
     * Plays an area skill animation at the specified coordinates.
     * @param playerId - The id of the player casting the skill.
     * @param skill - The skill identifier.
     * @param x - The target X coordinate.
     * @param y - The target Y coordinate.
     * @param rotation - The rotation of the area effect.
     */
    public addAreaSkillAnimation(playerId: number, skill: number, x: number, y: number, rotation: number): void {
        const animating = this.getObjectById(playerId);
        if (animating !== undefined && animating !== null) {
            const rotationMultiplier = 0x10;
            animating.rotateTo(rotation / rotationMultiplier);
            this.markDirty();
            // todo add effect
        }
    }

    /**
     * Plays a generic animation on an object, optionally targeting another.
     * @param animatingId - The id of the object playing the animation.
     * @param animation - The animation identifier.
     * @param targetId - The id of the target, or null.
     * @param direction - The direction to rotate to.
     */
    public addAnimation(animatingId: number, animation: number, targetId: number, direction: number): void {
        const animating = this.getObjectById(animatingId);
        if (animating !== undefined && animating !== null) {
            if (animation === World.rotationAnimationId) {
                animating.rotateTo(direction);
            } else {
                const rotationMultiplier = 0x10;
                animating.rotateTo(direction / rotationMultiplier);
            }

            this.markDirty();
        }

        if (targetId !== null) {
            const target = this.getObjectById(targetId);
            this.attacks.addAttack(animating, target);
            this.markDirty();
            // todo add effect instead of attack
        }
    }

    /**
     * Cleans up all objects and releases resources.
     */
    public dispose(): void {
        if (this.isDisposed) {
            return;
        }

        this.isDisposed = true;
        this.lastLabelObjectId = null;

        for (const id in this.objects) {
            if (this.objects.hasOwnProperty(id)) {
                const object = this.objects[id];
                this.remove(object);
                object.dispose();
            }
        }

        this.objects = {};

        this.remove(this.attacks);
        this.attacks.dispose();

        this.remove(this.terrainMesh);
        this.terrainMesh.geometry.dispose();
        this.terrainMaterial.dispose();
        this.terrainTexture?.dispose();
        this.terrainTexture = null;
    }

    /**
     * Sets the monster filter: while its text isn't empty, only the monsters whose name matches it
     * are visible. Players and the other NPCs stay visible. The comparison ignores the case.
     * @param mode - How the name is compared with the text.
     * @param text - The text; an empty one shows all monsters again.
     */
    public setMonsterFilter(mode: MonsterFilterMode, text: string): void {
        this.monsterFilterMode = mode;
        this.monsterFilterText = (text ?? "").trim().toLowerCase();
        for (const id in this.objects) {
            if (this.objects.hasOwnProperty(id)) {
                this.applyMonsterFilter(this.objects[id]);
            }
        }

        this.markDirty();
    }

    /**
     * Gets the monsters which match the monster filter, sorted by name.
     * @returns The matching monsters; empty when no filter is set.
     */
    public getMonsterFilterMatches(): MonsterFilterMatch[] {
        const matches: MonsterFilterMatch[] = [];
        if (this.monsterFilterText === "") {
            return matches;
        }

        for (const id in this.objects) {
            if (this.objects.hasOwnProperty(id)) {
                const obj = this.objects[id];
                if (obj instanceof NPC && obj.isMonster() && obj.visible) {
                    matches.push({ id: obj.data.id, name: getDisplayName(obj.data), x: obj.data.x, y: obj.data.y });
                }
            }
        }

        return matches.sort((a, b) => a.name.localeCompare(b.name) || a.id - b.id);
    }

    /**
     * Highlights a player by their character name.
     * @param playerName - The character name to search for.
     * @returns True if the player was found and highlighted, false otherwise.
     */
    public highlightPlayerByName(playerName: string): boolean {
        for (const id in this.objects) {
            if (this.objects.hasOwnProperty(id)) {
                const obj = this.objects[id];
                if (obj instanceof Player && obj.data.name.includes(`Character:[${playerName}]`)) {
                    this.highlightOn(obj.data.id);
                    return true;
                }
            }
        }
        return false;
    }

    /**
     * Highlights the object with the specified id.
     * @param objectId - The id of the object to highlight.
     */
    public highlightOn(objectId: number): void {
        const player = this.getObjectById(objectId) as Player;
        if (player != null) {
            player.data = { ... player.data, isHighlighted: true };
            if (player instanceof Player) {
                player.update();
            }

            this.markDirty();
        }
    }

    /**
     * Removes the highlight from the object with the specified id.
     * @param objectId - The id of the object to unhighlight.
     */
    public highlightOff(objectId: number): void {
        const player = this.getObjectById(objectId) as Player;
        if (player != null) {
            player.data = { ... player.data, isHighlighted: false };
            if (player instanceof Player) {
                player.update();
            }

            this.markDirty();
        }
    }

    /**
     * Shows an info label above the object with the specified id.
     * @param objectId - The id of the object.
     */
    public showLabel(objectId: number): void {
        this.hideLastLabel();
        const obj = this.getObjectById(objectId) as Attackable<ObjectData>;
        if (obj) {
            obj.showLabel();
            this.lastLabelObjectId = objectId;
            this.markDirty();
        }
    }

    /**
     * Hides the last shown info label.
     */
    public hideLastLabel(): void {
        if (this.lastLabelObjectId !== null) {
            const obj = this.getObjectById(this.lastLabelObjectId) as Attackable<ObjectData>;
            obj?.hideLabel();
            this.lastLabelObjectId = null;
            this.markDirty();
        }
    }

    /**
     * Called when the render target size changes. Updates the terrain shader pixel size.
     * @param newSize - The new render size in pixels.
     */
    public onSizeChanged(newSize: number): void {
        this.terrainMaterial.uniforms.tPixelSize.value = World.sideLength / newSize;
        this.markDirty();
    }

    /**
     * Adds a new non-player-character to the map with the specified data.
     * @param data - The NPC data.
     */
    public addNpc(data: NpcData): void {
        if (this.isDisposed) {
            return;
        }

        const npc = new NPC(data);
        this.addObjectMesh(npc);
        npc.respawn(data);
        this.applyMonsterFilter(npc);
        this.markDirty();
    }

    /**
     * Adds a new player to the map with the specified data.
     * @param data - The player data.
     */
    public addPlayer(data: PlayerData): void {
        if (this.isDisposed) {
            return;
        }

        const player = new Player(data);
        this.addObjectMesh(player);
        player.respawn(data);
        this.markDirty();
    }

    /**
     * Removes a batch of objects by their ids.
     * @param objectIds - The ids of the objects to remove.
     */
    public removeObjects(objectIds: number[]): void {
        if (!objectIds || objectIds.length === 0) {
            return;
        }

        for (const objectId of objectIds) {
            this.removeObject(objectId);
        }
    }

    /**
     * Removes the object with the specified id from the map.
     * @param objectId - The id of the object to remove.
     */
    public removeObject(objectId: number): void {
        const mesh = this.objects[objectId];
        if (mesh === undefined || mesh === null) {
            return;
        }

        logDebug("Removing object", mesh.data);
        this.remove(mesh as THREE.Object3D);
        delete this.objects[objectId];
        if (this.lastLabelObjectId === objectId) {
            this.lastLabelObjectId = null;
        }

        mesh.dispose();
        this.markDirty();
    }

    /**
     * Removes all objects from the map. The server calls it before it sends the whole
     * population again, e.g. after the browser reconnected.
     */
    public clear(): void {
        this.hideLastLabel();
        for (const objectId of Object.keys(this.objects)) {
            this.removeObject(Number(objectId));
        }
    }

    /**
     * Gets an object by its id.
     * @param objectId - The id of the object.
     * @returns The game object, or undefined if not found.
     */
    public getObjectById(objectId: number): GameObject {
        return this.objects[objectId];
    }

    /**
     * Shows or hides a monster according to the monster filter. Other objects are left alone.
     * @param obj - The object.
     */
    private applyMonsterFilter(obj: GameObject): void {
        if (!(obj instanceof NPC) || !obj.isMonster()) {
            return;
        }

        obj.visible = this.monsterFilterText === "" || this.matchesMonsterFilter(getDisplayName(obj.data));
        if (!obj.visible && this.lastLabelObjectId === obj.data.id) {
            this.hideLastLabel();
        }
    }

    private matchesMonsterFilter(name: string): boolean {
        const lowerName = name.toLowerCase();
        switch (this.monsterFilterMode) {
            case MonsterFilterMode.StartsWith:
                return lowerName.startsWith(this.monsterFilterText);
            case MonsterFilterMode.EndsWith:
                return lowerName.endsWith(this.monsterFilterText);
            default:
                return lowerName.includes(this.monsterFilterText);
        }
    }

    private addObjectMesh(mesh: GameObject): void {
        this.add(mesh);
        this.objects[mesh.data.id] = mesh;
    }
}
