export async function loadTake(player, stream) {
    clearTake(player);
    const bytes = await stream.arrayBuffer();
    player.src = URL.createObjectURL(new Blob([bytes], {type: 'audio/wav'}));
}

export function clearTake(player) {
    if (player?.src?.startsWith('blob:')) {
        player.pause();
        URL.revokeObjectURL(player.src);
        player.removeAttribute('src');
        player.load();
    }
}
