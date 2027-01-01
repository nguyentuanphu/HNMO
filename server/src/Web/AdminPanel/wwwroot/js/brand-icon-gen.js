// Generates a multi-size PNG-in-ICO (16, 32, 48, 256 px) from any uploaded PNG/JPEG/WebP data URL.
// Preserves aspect ratio with transparent borders (never stretches). Server validates every byte.
window.hnmoBuildBrandIconIco = async function (dataUrl) {
    if (!dataUrl || typeof dataUrl !== 'string') {
        return null;
    }
    try {
        const img = new Image();
        await new Promise((resolve, reject) => {
            img.onload = resolve;
            img.onerror = reject;
            img.src = dataUrl;
        });

        const sizes = [16, 32, 48, 256];
        const frames = [];
        for (const size of sizes) {
            const canvas = document.createElement('canvas');
            canvas.width = size;
            canvas.height = size;
            const ctx = canvas.getContext('2d');
            if (!ctx) {
                return null;
            }
            ctx.clearRect(0, 0, size, size);
            ctx.imageSmoothingEnabled = true;
            ctx.imageSmoothingQuality = 'high';

            const scale = Math.min(size / img.naturalWidth, size / img.naturalHeight);
            const drawW = Math.max(1, Math.round(img.naturalWidth * scale));
            const drawH = Math.max(1, Math.round(img.naturalHeight * scale));
            const drawX = Math.floor((size - drawW) / 2);
            const drawY = Math.floor((size - drawH) / 2);
            ctx.drawImage(img, drawX, drawY, drawW, drawH);

            const blob = await new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
            if (!blob) {
                return null;
            }
            const buf = new Uint8Array(await blob.arrayBuffer());
            frames.push({ size, bytes: buf });
        }

        const headerSize = 6 + frames.length * 16;
        let totalSize = headerSize;
        for (const f of frames) {
            totalSize += f.bytes.length;
        }
        if (totalSize > 256 * 1024) {
            return null;
        }

        const out = new Uint8Array(totalSize);
        const view = new DataView(out.buffer);
        view.setUint16(0, 0, true); // reserved
        view.setUint16(2, 1, true); // type = icon
        view.setUint16(4, frames.length, true); // count

        let dataOffset = headerSize;
        for (let i = 0; i < frames.length; i++) {
            const f = frames[i];
            const entryOff = 6 + i * 16;
            const dimByte = f.size >= 256 ? 0 : f.size;
            out[entryOff + 0] = dimByte;
            out[entryOff + 1] = dimByte;
            out[entryOff + 2] = 0;
            out[entryOff + 3] = 0;
            view.setUint16(entryOff + 4, 1, true); // planes
            view.setUint16(entryOff + 6, 32, true); // bpp
            view.setUint32(entryOff + 8, f.bytes.length, true);
            view.setUint32(entryOff + 12, dataOffset, true);
            out.set(f.bytes, dataOffset);
            dataOffset += f.bytes.length;
        }

        let binary = '';
        for (let i = 0; i < out.length; i++) {
            binary += String.fromCharCode(out[i]);
        }
        return btoa(binary);
    } catch {
        return null;
    }
};
