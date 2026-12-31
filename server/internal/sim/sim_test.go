package sim

import (
	"reflect"
	"testing"

	"strife/server/internal/rules"
)

func TestRunIsDeterministic(t *testing.T) {
	for name, cfg := range map[string]rules.Config{"default": rules.Default(), "original": rules.Original()} {
		t.Run(name, func(t *testing.T) {
			t.Parallel()
			a, err := Run(Town(cfg), 7)
			if err != nil {
				t.Fatal(err)
			}
			b, _ := Run(Town(cfg), 7)
			if !reflect.DeepEqual(a, b) {
				t.Fatalf("same seed gave different results:\n%+v\n%+v", a, b)
			}
			if a.Actions == 0 {
				t.Fatal("nobody did anything")
			}
		})
	}
}

func TestHexesAreDistinct(t *testing.T) {
	seen := map[[2]int]bool{}
	for _, h := range hexes(37) {
		if seen[h] {
			t.Fatalf("duplicate hex %v", h)
		}
		seen[h] = true
	}
}
