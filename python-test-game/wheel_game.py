"""
wheel_game.py  --  simple 3-lane test game for the EE 105 steering wheel

Run from the VS Code terminal:
    pip install pygame pyserial
    python wheel_game.py                 keyboard only
    python wheel_game.py --list          show the serial ports on this computer
    python wheel_game.py --port COM4     use the wheel (Mac: /dev/cu.usbmodemXXXX)

The wheel sends one text line per event: LEFT, RIGHT, JUMP, DUCK, START, PAUSE, END.
Lines that start with '#' are messages for humans and are ignored.

Keyboard (always works):
    A / D or arrows = change lane     W / Up = jump     S / Down = duck
    Enter = start     P = pause     Esc = end the run     close window = quit

Obstacles:
    YELLOW (low)  -> jump over it
    BLUE   (high) -> duck under it
    RED    (wall) -> change lane
"""

import argparse
import queue
import random
import threading

import pygame

# ---------------------------------------------------------------- settings
BAUD_RATE = 115200            # must match SERIAL_BAUD in the Arduino sketch

SCREEN_WIDTH = 480
SCREEN_HEIGHT = 720
FPS = 60

LANE_COUNT = 3
LANE_WIDTH = 120
ROAD_LEFT = (SCREEN_WIDTH - LANE_COUNT * LANE_WIDTH) // 2

PLAYER_Y = SCREEN_HEIGHT - 130    # the player stays at this height on screen
PLAYER_SIZE = 60
LANE_SLIDE_SPEED = 900            # pixels per second when changing lane

JUMP_TIME = 0.6                   # seconds in the air
DUCK_TIME = 0.6                   # seconds staying low

START_SPEED = 300                 # obstacle speed in pixels per second
SPEED_GAIN = 6                    # extra speed per second of play
MAX_SPEED = 800
OBSTACLE_GAP = 320                # distance between obstacles in pixels
OBSTACLE_HEIGHT = 40
USE_JUMP_AND_DUCK_OBSTACLES = True   # False = lanes-only game (red walls only)

COMMANDS = ("LEFT", "RIGHT", "JUMP", "DUCK", "START", "PAUSE", "END")

# colors (red, green, blue)
BLACK = (15, 15, 20)
ROAD = (45, 45, 55)
LINE = (90, 90, 100)
WHITE = (240, 240, 240)
GREEN = (80, 220, 120)
YELLOW = (240, 210, 60)
BLUE = (80, 170, 250)
RED = (235, 80, 80)
OBSTACLE_COLORS = {"low": YELLOW, "high": BLUE, "wall": RED}


# ---------------------------------------------------------------- serial input
def list_ports():
    """Print the serial ports so you can find the wheel's port name."""
    try:
        from serial.tools import list_ports as port_tools
    except ImportError:
        print("pyserial is not installed. Run: pip install pyserial")
        return
    ports = list(port_tools.comports())
    if not ports:
        print("No serial ports found.")
    for port in ports:
        print(port.device, "-", port.description)


def serial_reader(port_name, command_queue, stop_flag, show_lines):
    """Runs on a background thread. Puts each command word into the queue."""
    try:
        import serial
    except ImportError:
        print("pyserial is not installed. Run: pip install pyserial. Keyboard still works.")
        return
    try:
        port = serial.Serial(port_name, BAUD_RATE, timeout=0.1)
        port.dtr = True    # the Arduino may not send anything without this
    except Exception as error:
        print("Could not open", port_name, "-", error)
        print("Keyboard still works. (Is the Arduino Serial Monitor still open?)")
        return

    print("Reading the wheel on", port_name)
    while not stop_flag.is_set():
        try:
            raw = port.readline()            # waits up to 0.1 s for a line
        except Exception:
            print("Serial port stopped working (wheel unplugged?).")
            break
        line = raw.decode("ascii", errors="ignore").strip()
        if show_lines and line:
            print("wheel:", line)
        if line in COMMANDS:                 # '#' lines and numbers are ignored
            command_queue.put(line)
    port.close()


def keyboard_command(key):
    """Turn a key press into the same command words the wheel sends."""
    keys = {
        pygame.K_a: "LEFT", pygame.K_LEFT: "LEFT",
        pygame.K_d: "RIGHT", pygame.K_RIGHT: "RIGHT",
        pygame.K_w: "JUMP", pygame.K_UP: "JUMP",
        pygame.K_s: "DUCK", pygame.K_DOWN: "DUCK",
        pygame.K_RETURN: "START", pygame.K_p: "PAUSE", pygame.K_ESCAPE: "END",
    }
    return keys.get(key)


# ---------------------------------------------------------------- game
def lane_center_x(lane):
    return ROAD_LEFT + lane * LANE_WIDTH + LANE_WIDTH // 2


class Game:
    def __init__(self):
        self.state = "ready"          # ready, playing, paused, gameover
        self.best_score = 0
        self.reset()

    def reset(self):
        self.lane = 1                 # 0 = left, 1 = middle, 2 = right
        self.player_x = float(lane_center_x(self.lane))
        self.jump_timer = -1.0        # below 0 means "not jumping"
        self.duck_timer = -1.0        # below 0 means "not ducking"
        self.obstacles = []           # each one is a dict: lane, kind, y
        self.distance_since_spawn = 0.0
        self.speed = float(START_SPEED)
        self.score = 0.0

    # ---- commands (from the wheel or the keyboard) ----
    def handle_command(self, command):
        if command == "START":
            if self.state in ("ready", "gameover"):
                self.reset()
                self.state = "playing"
            elif self.state == "paused":
                self.state = "playing"
        elif command == "PAUSE":
            if self.state == "playing":
                self.state = "paused"
            elif self.state == "paused":
                self.state = "playing"
        elif command == "END":
            if self.state in ("playing", "paused"):
                self.end_run()
        elif self.state == "playing":
            self.handle_move(command)

    def handle_move(self, command):
        on_ground = self.jump_timer < 0
        ducking = self.duck_timer >= 0
        if command == "LEFT":
            self.lane = max(0, self.lane - 1)
        elif command == "RIGHT":
            self.lane = min(LANE_COUNT - 1, self.lane + 1)
        elif command == "JUMP" and on_ground and not ducking:
            self.jump_timer = 0.0
        elif command == "DUCK" and on_ground and not ducking:
            self.duck_timer = 0.0

    def end_run(self):
        self.state = "gameover"
        self.best_score = max(self.best_score, int(self.score))

    # ---- one step of the game (dt = seconds since the last frame) ----
    def update(self, dt):
        if self.state != "playing":
            return

        self.score += 10 * dt
        self.speed = min(MAX_SPEED, self.speed + SPEED_GAIN * dt)

        self.update_player(dt)
        self.update_obstacles(dt)
        if self.player_is_hit():
            self.end_run()

    def update_player(self, dt):
        if self.jump_timer >= 0:
            self.jump_timer += dt
            if self.jump_timer >= JUMP_TIME:
                self.jump_timer = -1.0
        if self.duck_timer >= 0:
            self.duck_timer += dt
            if self.duck_timer >= DUCK_TIME:
                self.duck_timer = -1.0

        # slide toward the center of the current lane
        target = lane_center_x(self.lane)
        step = LANE_SLIDE_SPEED * dt
        if abs(target - self.player_x) <= step:
            self.player_x = float(target)
        elif target > self.player_x:
            self.player_x += step
        else:
            self.player_x -= step

    def update_obstacles(self, dt):
        move = self.speed * dt
        for obstacle in self.obstacles:
            obstacle["y"] += move
        self.obstacles = [o for o in self.obstacles if o["y"] < SCREEN_HEIGHT + 50]

        # spawn by distance (not time) so the gaps stay fair as speed goes up
        self.distance_since_spawn += move
        if self.distance_since_spawn >= OBSTACLE_GAP:
            self.distance_since_spawn = 0.0
            kinds = ("low", "high", "wall") if USE_JUMP_AND_DUCK_OBSTACLES else ("wall",)
            self.obstacles.append({
                "lane": random.randrange(LANE_COUNT),
                "kind": random.choice(kinds),
                "y": -float(OBSTACLE_HEIGHT),
            })

    def player_rect(self):
        half = PLAYER_SIZE // 2
        return pygame.Rect(int(self.player_x) - half, PLAYER_Y - half, PLAYER_SIZE, PLAYER_SIZE)

    def obstacle_rect(self, obstacle):
        width = LANE_WIDTH - 20
        x = lane_center_x(obstacle["lane"]) - width // 2
        return pygame.Rect(x, int(obstacle["y"]), width, OBSTACLE_HEIGHT)

    def player_is_hit(self):
        jumping = self.jump_timer >= 0
        ducking = self.duck_timer >= 0
        player = self.player_rect()
        for obstacle in self.obstacles:
            if not player.colliderect(self.obstacle_rect(obstacle)):
                continue
            if obstacle["kind"] == "low" and jumping:
                continue                  # jumped over it
            if obstacle["kind"] == "high" and ducking:
                continue                  # ducked under it
            return True
        return False

    # ---- drawing ----
    def draw(self, screen, font, big_font):
        screen.fill(BLACK)
        road = pygame.Rect(ROAD_LEFT, 0, LANE_COUNT * LANE_WIDTH, SCREEN_HEIGHT)
        pygame.draw.rect(screen, ROAD, road)
        for i in range(1, LANE_COUNT):
            x = ROAD_LEFT + i * LANE_WIDTH
            pygame.draw.line(screen, LINE, (x, 0), (x, SCREEN_HEIGHT), 2)

        for obstacle in self.obstacles:
            color = OBSTACLE_COLORS[obstacle["kind"]]
            pygame.draw.rect(screen, color, self.obstacle_rect(obstacle), border_radius=6)

        self.draw_player(screen)

        text = font.render(f"Score: {int(self.score)}   Best: {self.best_score}", True, WHITE)
        screen.blit(text, (10, 10))

        messages = {
            "ready": "Press START (Enter)",
            "paused": "PAUSED",
            "gameover": "GAME OVER - press START",
        }
        if self.state in messages:
            label = big_font.render(messages[self.state], True, WHITE)
            screen.blit(label, label.get_rect(center=(SCREEN_WIDTH // 2, SCREEN_HEIGHT // 3)))

    def draw_player(self, screen):
        # Seen from above: jumping looks bigger (closer to you), ducking looks smaller.
        size = PLAYER_SIZE
        if self.jump_timer >= 0:
            t = self.jump_timer / JUMP_TIME               # 0 to 1 during the jump
            size = int(PLAYER_SIZE * (1 + 1.6 * t * (1 - t)))
        elif self.duck_timer >= 0:
            size = int(PLAYER_SIZE * 0.6)
        rect = pygame.Rect(0, 0, size, size)
        rect.center = (int(self.player_x), PLAYER_Y)
        pygame.draw.rect(screen, GREEN, rect, border_radius=10)


# ---------------------------------------------------------------- main
def main():
    parser = argparse.ArgumentParser(description="3-lane test game for the steering wheel")
    parser.add_argument("--port", help="serial port of the wheel, for example COM4")
    parser.add_argument("--list", action="store_true", help="list serial ports and exit")
    parser.add_argument("--show-lines", action="store_true", help="print every line from the wheel")
    args = parser.parse_args()

    if args.list:
        list_ports()
        return

    command_queue = queue.Queue()
    stop_flag = threading.Event()
    if args.port:
        thread = threading.Thread(
            target=serial_reader,
            args=(args.port, command_queue, stop_flag, args.show_lines),
            daemon=True,
        )
        thread.start()
    else:
        print("No --port given: keyboard only.")

    pygame.init()
    screen = pygame.display.set_mode((SCREEN_WIDTH, SCREEN_HEIGHT))
    pygame.display.set_caption("EE 105 Wheel Test Game")
    font = pygame.font.Font(None, 30)
    big_font = pygame.font.Font(None, 44)
    clock = pygame.time.Clock()
    game = Game()

    running = True
    while running:
        dt = clock.tick(FPS) / 1000.0          # seconds since the last frame

        for event in pygame.event.get():
            if event.type == pygame.QUIT:
                running = False
            elif event.type == pygame.KEYDOWN:
                command = keyboard_command(event.key)
                if command:
                    game.handle_command(command)

        while not command_queue.empty():        # commands from the wheel
            game.handle_command(command_queue.get())

        game.update(dt)
        game.draw(screen, font, big_font)
        pygame.display.flip()

    stop_flag.set()
    pygame.quit()


if __name__ == "__main__":
    main()
