import { useEffect, useSyncExternalStore } from "react";
import { notifications } from "@mantine/notifications";
import { useMe } from "../api/queries";
import { gameClient, hubErrorMessage } from "./gameClient";

export function useGameState() {
  return useSyncExternalStore(gameClient.subscribe, gameClient.getState);
}

/** Connects while signed in, disconnects on sign-out. Mount once near the root. */
export function useGameConnection() {
  const { data: me } = useMe();
  const signedIn = !!me;
  useEffect(() => {
    if (signedIn) void gameClient.start();
    else void gameClient.stop();
  }, [signedIn]);
}

/** Runs a hub action and shows the server's message if it fails. */
export async function runAction<T>(action: () => Promise<T>): Promise<T | undefined> {
  try {
    return await action();
  } catch (e) {
    notifications.show({ color: "red", title: "Couldn't do that", message: hubErrorMessage(e) });
    return undefined;
  }
}

/**
 * Opening or joining another room leaves the current one. If a game is running there, ask first,
 * so it isn't forfeited (and counted as a loss) by surprise.
 */
export function confirmLeavingCurrentGame(): boolean {
  const room = gameClient.getState().room;
  if (room?.status !== "Playing") return true;
  return window.confirm("You're in the middle of a game. Leave it (counts as a loss) and continue?");
}
