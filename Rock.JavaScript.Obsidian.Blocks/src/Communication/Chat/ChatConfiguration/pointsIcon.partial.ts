// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//

/** Each side of the picture in pixels, the most the server keeps. */
const iconSide = 96;

/**
 * Where a picture goes on the square: whole, as large as fits, in the middle.
 *
 * @param width The picture's own width, or 0 where it has none, as some drawings do not.
 * @param height The picture's own height, or 0 where it has none.
 */
export function placeOnSquare(width: number, height: number): { left: number, top: number, width: number, height: number } {
    const scale = iconSide / Math.max(width, height, 1);
    const drawn = width && height ? { width: width * scale, height: height * scale } : { width: iconSide, height: iconSide };

    return { left: (iconSide - drawn.width) / 2, top: (iconSide - drawn.height) / 2, ...drawn };
}

/**
 * Redraws a picture chosen for a point as a small square PNG, whatever kind and size it was. A
 * message shows it at the height of a line, so everyone in chat fetches only what they see, and a
 * drawing that could carry code is only ever a picture.
 *
 * @param file The picture as chosen.
 *
 * @returns The PNG to upload.
 */
export async function toPointsIcon(file: File): Promise<File> {
    const url = URL.createObjectURL(file);

    try {
        const picture = new Image();
        picture.src = url;
        await picture.decode().catch(() => {
            throw new Error("This file is not a picture that can be shown here.");
        });

        const canvas = document.createElement("canvas");
        canvas.width = iconSide;
        canvas.height = iconSide;
        const place = placeOnSquare(picture.naturalWidth, picture.naturalHeight);
        const context = canvas.getContext("2d");
        if (context) {
            context.imageSmoothingQuality = "high";
            context.drawImage(picture, place.left, place.top, place.width, place.height);
        }

        const blob = await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, "image/png"));
        if (!blob) {
            throw new Error("The picture could not be prepared.");
        }

        return new File([blob], file.name.replace(/\.[^.]*$/, "") + ".png", { type: "image/png" });
    }
    finally {
        URL.revokeObjectURL(url);
    }
}
