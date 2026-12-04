import {
  ActionIcon,
  Button,
  Chip,
  Group,
  Popover,
  Stack,
  Text,
  Tooltip,
} from "@mantine/core";
import { notifications } from "@mantine/notifications";
import {
  IconThumbDown,
  IconThumbDownFilled,
  IconThumbUp,
  IconThumbUpFilled,
} from "@tabler/icons-react";
import { useState } from "react";
import { useAiFeedback } from "../api/ai";

interface Props {
  interactionId: string;
  /** What is being rated, for screen readers ("this hint", "this message"). */
  label: string;
  /** Bingo words: on thumbs down, let the player pick the words that don't fit. */
  words?: string[];
}

/** 👍/👎 on an AI answer. One rating per player; clicking again changes it. Ratings feed the admin AI lab. */
export function AiFeedback({ interactionId, label, words }: Props) {
  const feedback = useAiFeedback();
  const [rating, setRating] = useState<boolean | null>(null);
  const [picking, setPicking] = useState(false);
  const [flagged, setFlagged] = useState<string[]>([]);

  const send = (positive: boolean, flaggedWords?: string[]) =>
    feedback.mutate(
      { interactionId, positive, flaggedWords },
      {
        onSuccess: () => {
          setRating(positive);
          setPicking(false);
        },
        onError: (e) =>
          notifications.show({ color: "red", message: e.message }),
      },
    );

  const down = (
    <Tooltip label="Not good" withArrow>
      <ActionIcon
        variant="subtle"
        color={rating === false ? "red" : "gray"}
        size="sm"
        aria-label={`Rate ${label} as not good`}
        aria-pressed={rating === false}
        loading={feedback.isPending && !picking}
        onClick={() => (words?.length ? setPicking((p) => !p) : send(false))}
      >
        {rating === false ? (
          <IconThumbDownFilled size={14} />
        ) : (
          <IconThumbDown size={14} />
        )}
      </ActionIcon>
    </Tooltip>
  );

  return (
    <Group gap={2} wrap="nowrap">
      <Tooltip label="Good" withArrow>
        <ActionIcon
          variant="subtle"
          color={rating === true ? "teal" : "gray"}
          size="sm"
          aria-label={`Rate ${label} as good`}
          aria-pressed={rating === true}
          onClick={() => send(true)}
        >
          {rating === true ? (
            <IconThumbUpFilled size={14} />
          ) : (
            <IconThumbUp size={14} />
          )}
        </ActionIcon>
      </Tooltip>
      {words?.length ? (
        <Popover
          opened={picking}
          onChange={setPicking}
          width={320}
          position="bottom-end"
          withArrow
          trapFocus
        >
          <Popover.Target>{down}</Popover.Target>
          <Popover.Dropdown>
            <Stack gap="xs">
              <Text size="sm" fw={600}>
                Which words don't fit the theme? (optional)
              </Text>
              <Chip.Group multiple value={flagged} onChange={setFlagged}>
                <Group gap={4} mah={180} style={{ overflowY: "auto" }}>
                  {words.map((w) => (
                    <Chip
                      key={w}
                      value={w}
                      size="xs"
                      color="red"
                      variant="outline"
                    >
                      {w}
                    </Chip>
                  ))}
                </Group>
              </Chip.Group>
              <Button
                size="xs"
                color="red"
                loading={feedback.isPending}
                onClick={() => send(false, flagged)}
              >
                Send
              </Button>
            </Stack>
          </Popover.Dropdown>
        </Popover>
      ) : (
        down
      )}
    </Group>
  );
}
